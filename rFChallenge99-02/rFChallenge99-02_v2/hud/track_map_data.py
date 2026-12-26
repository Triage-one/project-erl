"""Small, read-only live track-map snapshots and fixed world-to-map geometry."""
import ctypes as c
import math
import struct

from rfactor_telemetry import (RFactorPedals, SNAPSHOT_SIZE, FULL_SNAPSHOT_SIZE,
                               VEHICLE_OFFSET, VEHICLE_SIZE, decode_ansi, decode_pedals)
from track_geometry import track_path

MAP_ROW_SIZE = 16


def decode_map(data):
    _, stamp = decode_pedals(data)
    if not data[618]:
        return None, stamp
    count = struct.unpack_from('<i', data, 607)[0]
    if not 0 <= count <= 128 or len(data) != SNAPSHOT_SIZE+count*MAP_ROW_SIZE:
        raise ValueError('Eksik harita verisi')
    cars = []
    for i in range(count):
        at = SNAPSHOT_SIZE+i*MAP_ROW_SIZE
        player, control, pits, place = struct.unpack_from('<BbBB', data, at)
        x, _, z = struct.unpack_from('<fff', data, at+4)
        if not place or player not in (0, 1) or not all(math.isfinite(v) for v in (x, z)):
            continue
        if player:
            # Local physics position is fresher than the scoring position.
            x, _, z = struct.unpack_from('<fff', data, 140)
            if not all(math.isfinite(v) for v in (x, z)):
                continue
        cars.append(dict(place=place, player=bool(player), x=x, z=z))
    track = decode_ansi(data[76:140].split(b'\0', 1)[0])
    track_length = struct.unpack_from('<f', data, 603)[0]
    if not math.isfinite(track_length) or track_length <= 0:
        track_length = None
    return dict(track=track, track_length=track_length, cars=cars), stamp


class RFactorMapTelemetry(RFactorPedals):
    snapshot_size = FULL_SNAPSHOT_SIZE

    def copy_snapshot(self, pointer):
        header = c.string_at(pointer, SNAPSHOT_SIZE)
        count = struct.unpack_from('<i', header, 607)[0]
        if not header[618] or not 0 <= count <= 128:
            return header
        return header+b''.join(
            c.string_at(pointer+VEHICLE_OFFSET+i*VEHICLE_SIZE+148, 4)+
            c.string_at(pointer+VEHICLE_OFFSET+i*VEHICLE_SIZE+204, 12)
            for i in range(count))

    def decode(self, data):
        frame, stamp = decode_map(data)
        if frame is None:
            return None, stamp
        has_player = any(car['player'] for car in frame['cars'])
        held = self._hold_scoring_frame(frame, has_player)
        if not has_player and held is not frame and len(data) >= 152:
            # Keep the player marker moving using live 90Hz physics position during brief scoring overwrites.
            x, _, z = struct.unpack_from('<fff', data, 140)
            if math.isfinite(x) and math.isfinite(z):
                cars = [dict(car, x=x, z=z) if car['player'] else car for car in held['cars']]
                return dict(held, cars=cars), stamp
        return held, stamp


class MapGeometry:
    def __init__(self, points, width, height, padding=24):
        if len(points) < 3 or not all(math.isfinite(v) for p in points for v in p):
            raise ValueError('Gecersiz pist geometrisi')
        self.xmin = min(p[0] for p in points)
        xmax = max(p[0] for p in points)
        zmin = min(p[1] for p in points)
        self.zmax = max(p[1] for p in points)
        dx, dz = xmax-self.xmin, self.zmax-zmin
        if max(dx, dz) <= 0:
            raise ValueError('Bos pist geometrisi')
        self.scale = min((width-2*padding)/max(1, dx), (height-2*padding)/max(1, dz))
        self.ox = (width-dx*self.scale)/2
        self.oy = (height-dz*self.scale)/2
        # Static outline: discard only consecutive subpixel points.
        selected = []
        for p in points:
            xy = self.xy(*p)
            if not selected or math.dist(selected[-1], xy) >= 1:
                selected.append(xy)
        selected.append(self.xy(*points[0]))
        # Every outline point is stroked again whenever a marker moves, so a
        # straight keeps only its ends. The line stays within a quarter pixel.
        keep = {0, len(selected)-1}
        stack = [(0, len(selected)-1)]
        while stack:
            first, last = stack.pop()
            (ax, ay), (bx, by) = selected[first], selected[last]
            dx, dy = bx-ax, by-ay
            norm = dx*dx+dy*dy
            worst, index = .25, None
            for i in range(first+1, last):
                px, py = selected[i][0]-ax, selected[i][1]-ay
                t = max(0, min(1, (px*dx+py*dy)/norm)) if norm else 0
                error = math.hypot(px-t*dx, py-t*dy)
                if error > worst:
                    worst, index = error, i
            if index is not None:
                keep.add(index)
                stack += [(first, index), (index, last)]
        self.outline = tuple(v for i in sorted(keep) for v in selected[i])

    def xy(self, x, z):
        return self.ox+(x-self.xmin)*self.scale, self.oy+(self.zmax-z)*self.scale


def load_map(track, width, height, track_length=None):
    _, segments, _ = track_path(track, track_length)
    return MapGeometry([(a[1][0], a[1][2]) for a, _ in segments], width, height)
