"""Cached, vehicle-specific fuel capacity resolution from local mod physics."""
import json
import math
import os
from pathlib import Path
import re
import threading
import time

from game_config import atomic_write_text, game_directory, state_read_paths, write_state_text
from rfactor_telemetry import decode_ansi

CACHE = Path(__file__).parent/'cache/fuel-capacities.json'
LOCK = threading.RLock()
INDEXES = {}


def fields(path):
    text = decode_ansi(path.read_bytes())
    return '\n'.join(line.split('//', 1)[0].strip() for line in text.splitlines())


def value(text, key):
    values = re.findall(r'^\s*'+re.escape(key)+r'\s*=\s*([^\r\n]+)', text, re.I | re.M)
    return values[0].strip().strip('"') if len(values) == 1 else None


def capacity_from_range(text):
    raw = value(text, 'FuelRange')
    if raw is None:
        return None
    try:
        start, step, count = [float(v.strip()) for v in raw.strip('()').split(',')]
    except ValueError:
        return None
    maximum = start+step*(count-1)
    if not all(math.isfinite(v) for v in (start, step, count, maximum)):
        return None
    return maximum if start >= 0 and step > 0 and count >= 1 and count.is_integer() and 0 < maximum <= 2000 else None


class CapacityIndex:
    def __init__(self, game=None, cache=CACHE):
        self.game = Path(game if game is not None else game_directory()).resolve()
        self.cache = Path(cache)
        self.checked = -math.inf
        self.signature = None
        self.entries = {}

    def refresh(self, force=False):
        if not force and time.monotonic()-self.checked < 5:
            return
        paths = []
        for base in (self.game/'ModData', self.game/'GameData/Vehicles'):
            try:
                is_dir = base.is_dir()
            except OSError:
                is_dir = False
            if is_dir:
                for directory, _, names in os.walk(base):
                    for name in names:
                        if Path(name).suffix.lower() in ('.veh', '.hdv', '.ini'):
                            path = Path(directory)/name
                            try:
                                stat = path.stat()
                            except OSError:
                                continue
                            paths.append((str(path), stat.st_size, stat.st_mtime_ns))
        signature = sorted(paths)
        self.checked = time.monotonic()
        if signature == self.signature:
            return
        saved = {}
        candidates = state_read_paths(self.cache) if self.cache == CACHE else (self.cache,)
        for candidate in candidates:
            try:
                loaded = json.loads(candidate.read_text(encoding='utf-8'))
                if isinstance(loaded, dict):
                    saved = loaded
                    break
            except (OSError, ValueError):
                continue
        if (isinstance(saved, dict) and saved.get('version') == 1 and saved.get('game') == str(self.game) and
                saved.get('signature') == [list(p) for p in signature] and isinstance(saved.get('entries'), dict)):
            self.entries = saved['entries']
            self.signature = signature
            return
        available = [Path(p[0]) for p in signature]
        entries = {}
        for vehicle in (p for p in available if p.suffix.lower() == '.veh'):
            relative = vehicle.relative_to(self.game)
            mod = relative.parts[1].casefold() if relative.parts[0].casefold() == 'moddata' else ''
            key = mod+'|'+vehicle.name.casefold()
            try:
                text = fields(vehicle)
                hdv = self.resolve(vehicle, value(text, 'HDVehicle'), available)
                upgrades_name = value(text, 'Upgrades')
                upgrades = self.resolve(vehicle, upgrades_name, available) if upgrades_name else None
                if hdv is None or (upgrades_name and upgrades is None):
                    continue
                if upgrades and re.search(r'\b(?:FuelRange|FuelCapacity)\s*=', fields(upgrades), re.I):
                    continue
                capacity = capacity_from_range(fields(hdv))
                if capacity is not None:
                    entries.setdefault(key, []).append(dict(litres=capacity, vehicle=str(vehicle), hdv=str(hdv)))
            except (OSError, ValueError):
                continue
        self.entries, self.signature = entries, signature
        payload = dict(version=1, game=str(self.game), signature=signature, entries=entries)
        text = json.dumps(payload, ensure_ascii=False)
        if self.cache == CACHE:
            try:
                write_state_text(self.cache, text)
            except OSError:
                pass
        else:
            try:
                atomic_write_text(self.cache, text)
            except OSError:
                pass

    def resolve(self, vehicle, name, available):
        if not name:
            return None
        parent = vehicle.parent
        while parent.is_relative_to(self.game):
            candidate = (parent/name.replace('\\', '/')).resolve()
            if candidate.is_relative_to(self.game) and candidate.is_file():
                return candidate
            if parent == self.game:
                break
            parent = parent.parent
        matches = [p for p in available if p.name.casefold() == Path(name).name.casefold()]
        return matches[0] if len(matches) == 1 else None

    def lookup(self, vehicle_file, mod=''):
        self.refresh()
        mod_name = Path(mod.replace('\\', '/')).stem.casefold()
        name = Path(vehicle_file.replace('\\', '/')).name.casefold()
        key = mod_name+'|'+name
        candidates = self.entries.get(key, [])
        if not candidates:
            mods = self.game/'ModData'
            try:
                mods_dir = mods.is_dir()
            except OSError:
                mods_dir = False
            if mod_name and mods_dir and any(d.is_dir() and d.name.casefold() == mod_name for d in mods.iterdir()):
                return None
            candidates = [entry for k, values in self.entries.items() if k.split('|', 1)[1] == name for entry in values]
        return candidates[0] if len(candidates) == 1 else None


def fuel_capacity(vehicle_file, mod='', game=None):
    game = game if game is not None else game_directory()
    with LOCK:
        key = os.path.normcase(os.path.abspath(game))
        index = INDEXES.get(key)
        if index is None:
            index = INDEXES[key] = CapacityIndex(game)
        return index.lookup(vehicle_file, mod)
