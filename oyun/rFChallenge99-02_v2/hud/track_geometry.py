"""Project recorded world positions onto a mod's AIW main path."""
from functools import lru_cache
import math
import re
import threading

from game_config import game_directory
from rfactor_telemetry import decode_ansi


def track_path(track, track_length=None):
    # Keyed by install too: two games may ship different tracks with the same name.
    # Quantize track_length to 1m buckets so cache stays bounded while disambiguating
    # duplicate TrackNames (e.g. Nurburgring 2001 4527m vs Nurburgring 2006 5148m).
    length_key = round(track_length) if isinstance(track_length, (int, float)) and math.isfinite(track_length) and track_length > 0 else None
    return _track_path(track, game_directory(), length_key)


@lru_cache(maxsize=64)
def _track_path(track, game, length_key=None):
    locations = game/'GameData'/'Locations'
    if not locations.is_dir():
        raise ValueError(f'{track}: mesafe eşleştirmesi için pistin açık AIW dosyası bulunamadı.')
    candidates = []
    for gdb in locations.rglob('*'):
        if gdb.suffix.lower() != '.gdb':
            continue
        try:
            text = decode_ansi(gdb.read_bytes())
        except OSError:
            continue
        match = re.search(r'^\s*TrackName\s*=\s*(.*?)\s*$', text, re.M | re.I)
        if not match or match[1].strip().strip('"').casefold() != track.casefold():
            continue
        try:
            aiw = next((p for p in gdb.parent.iterdir() if p.suffix.lower() == '.aiw' and p.stem.lower() == gdb.stem.lower()), None)
        except OSError:
            continue
        if aiw is None:
            continue
        try:
            raw = decode_ansi(aiw.read_bytes())
        except OSError:
            continue
        length_match = re.search(r'^\s*lap_length\s*=\s*([\d.]+)', raw, re.M | re.I)
        if not length_match:
            continue
        length = float(length_match[1])
        if not math.isfinite(length) or length <= 0:
            continue
        candidates.append((length, raw))
        if length_key is None:
            break
    if not candidates:
        raise ValueError(f'{track}: mesafe eşleştirmesi için pistin açık AIW dosyası bulunamadı.')
    if length_key is not None and len(candidates) > 1:
        candidates.sort(key=lambda item: abs(item[0] - length_key))
    for length, raw in candidates:
        points = []
        for block in re.split(r'^\s*wp_pos\s*=\s*', raw, flags=re.M | re.I)[1:]:
            def values(key):
                found = re.search(r'^\s*'+key+r'\s*=\s*\(([^)]+)\)', block, re.M | re.I)
                if not found:
                    return None
                return [float(v) for v in found[1].split(',')]
            branch = values('wp_branchID')
            bits = values('wp_bitfields')
            score = values('wp_score')
            if not branch or not bits or not score or len(score) < 2:
                continue
            if branch[0] != 0 or int(bits[0]) & 1:
                continue
            try:
                pos = tuple(float(v) for v in block.split(')', 1)[0].lstrip('(').split(','))
            except ValueError:
                continue
            if len(pos) < 3 or not all(math.isfinite(v) for v in pos[:3]):
                continue
            points.append((score[1], pos[:3]))
        if len(points) < 3:
            continue
        points.sort()
        # Some AIW files (e.g. Silverstone2006) have wp_score slightly exceeding lap_length,
        # which would cause modulo-length projection to wrap to ~0m before the finish line.
        max_score = points[-1][0]
        if max_score >= length:
            scale = (length - 0.5) / max_score if max_score > 0 else 1.0
            points = [(d * scale, pos) for d, pos in points]
        segments, grid = [], {}
        for a, b in zip(points, points[1:]+points[:1]):
            index = len(segments)
            segments.append((a, b))
            for gx in range(math.floor(min(a[1][0], b[1][0])/100), math.floor(max(a[1][0], b[1][0])/100)+1):
                for gz in range(math.floor(min(a[1][2], b[1][2])/100), math.floor(max(a[1][2], b[1][2])/100)+1):
                    grid.setdefault((gx, gz), []).append(index)
        return length, segments, grid
    raise ValueError(f'{track}: mesafe eşleştirmesi için pistin açık AIW dosyası bulunamadı.')


_lock = threading.Lock()
_indices = {}


def project(track, row, track_length=None):
    if track_length is None:
        track_length = row.get('track_length') if isinstance(row, dict) else None
    geometry = track_path(track, track_length)
    length, segments, grid = geometry
    if not math.isfinite(length) or length <= 0:
        raise ValueError('Geçersiz pist uzunluğu.')
    index_key = (track, round(length))
    with _lock:
        entry = _indices.get(index_key)
        if entry is None or entry[0] is not geometry:
            prepared = []
            for (distance, a), (end, b) in segments:
                vx, vy, vz = b[0]-a[0], b[1]-a[1], b[2]-a[2]
                prepared.append((distance, a[0], a[1], a[2], vx, vy, vz,
                                 vx*vx+vy*vy+vz*vz, (end-distance) % length))
            if len(_indices) >= 64:
                _indices.pop(next(iter(_indices)))
            entry = (geometry, prepared, {})
            _indices[index_key] = entry
        prepared, cells = entry[1], entry[2]
        x, y, z = row['x'], row['y'], row['z']
        gx, gz = math.floor(x/100), math.floor(z/100)
        candidates = cells.get((gx, gz))
        if candidates is None:
            candidates = tuple({i for dx in (-1, 0, 1) for dz in (-1, 0, 1) for i in grid.get((gx+dx, gz+dz), [])})
            cells[(gx, gz)] = candidates
    if not candidates:
        raise ValueError('Araç konumu pist hattıyla eşleştirilemedi.')
    best = None
    for i in candidates:
        distance, ax, ay, az, vx, vy, vz, norm, span = prepared[i]
        dx, dy, dz = x-ax, y-ay, z-az
        t = max(0, min(1, (dx*vx+dy*vy+dz*vz)/norm)) if norm else 0
        ex, ey, ez = dx-t*vx, dy-t*vy, dz-t*vz
        error = ex*ex+ey*ey+ez*ez
        d = (distance+t*span) % length
        if best is None or error < best[0]:
            best = error, d
    return best[1]
