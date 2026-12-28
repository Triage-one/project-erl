"""Nominal engine lifetime (LifetimeAvg, game seconds) for a vehicle description."""
import os
from pathlib import Path
import re

from fuel_capacity import fields, value


def find_file(start, name, game, suffix=''):
    """Search the vehicle folder and its parents up to the game root."""
    if not name:
        return None
    name = name.replace('\\', '/')
    if suffix and not name.lower().endswith(suffix):
        name += suffix
    parent = start.parent
    while True:
        for candidate in (parent/name, parent/Path(name).name):
            if candidate.is_file():
                return candidate
        if parent == game or parent == parent.parent:
            return None
        parent = parent.parent


def vehicle_lifetime(vehicle, game):
    text = fields(vehicle)
    hdv = find_file(vehicle, value(text, 'HDVehicle'), game)
    if hdv is None:
        return None
    section = re.search(r'^\[ENGINE\]$(.*?)(?=^\[|\Z)', fields(hdv), re.I | re.M | re.S)
    engine = find_file(hdv, value(section.group(1), 'Normal') if section else None, game, '.ini')
    if engine is None:
        return None
    try:
        lifetime = float(value(fields(engine), 'LifetimeAvg'))
    except (TypeError, ValueError):
        return None
    return lifetime if 0 < lifetime < 1e7 else None


class EngineLifetimes:
    def __init__(self, game):
        self.game = Path(game).resolve()
        self.vehicles = None
        self.cache = {}

    def lookup(self, description):
        """LifetimeAvg of the car, or None when unknown or the name is ambiguous."""
        if not description:
            return None
        key = description.strip().casefold()
        if key not in self.cache:
            if self.vehicles is None:
                self.vehicles = {}
                for base in (self.game/'ModData', self.game/'GameData/Vehicles'):
                    for directory, _, names in os.walk(base):
                        for name in names:
                            if name.lower().endswith('.veh'):
                                path = Path(directory)/name
                                try:
                                    found = value(fields(path), 'Description')
                                except OSError:
                                    continue
                                if found:
                                    self.vehicles.setdefault(found.strip().casefold(), []).append(path)
            values = []
            for path in self.vehicles.get(key, []):
                try:
                    values.append(vehicle_lifetime(path, self.game))
                except OSError:
                    values.append(None)
            # The same driver name exists in several seasons; accept only near-identical engines.
            self.cache[key] = (max(values) if values and None not in values and max(values) <= min(values)*1.1
                               else None)
        return self.cache[key]
