"""Read-only pedal acquisition and bounded, gap-aware graph history."""
from collections import deque
import ctypes as c
from ctypes import wintypes as w
import math
import threading
import time

class Pad(c.Structure):
    _fields_ = [('buttons', c.c_uint16), ('lt', c.c_uint8), ('rt', c.c_uint8),
                ('lx', c.c_int16), ('ly', c.c_int16), ('rx', c.c_int16), ('ry', c.c_int16)]


class State(c.Structure):
    _fields_ = [('packet', c.c_uint32), ('pad', Pad)]


class PedalSource:
    def __init__(self, telemetry=None):
        self.telemetry = telemetry
        self.in_car = False
        self.status = 'Bağlantı bekleniyor'
        self.slot = None
        self.scan_at = 0
        if telemetry is None:
            self.api = c.WinDLL('xinput1_4').XInputGetState
            self.api.argtypes = [w.DWORD, c.POINTER(State)]
            self.api.restype = w.DWORD

    def read(self):
        if self.telemetry is not None:
            values = self.telemetry.read()
            self.in_car, self.status = self.telemetry.in_car, self.telemetry.status
            if values is None:
                return None
            data = self.telemetry.raw_snapshot
            if data is None or self.telemetry.stamp is None or len(data) < 591:
                return None
            context = data[12:140]+data[587:591]
            return dict(time=self.telemetry.stamp[0], values=values, context=context)
        now = time.monotonic()
        state = State()
        if self.slot is None and now >= self.scan_at:
            self.slot = next((i for i in range(4) if self.api(i, c.byref(state)) == 0), None)
            self.scan_at = now+1
        self.in_car = self.slot is not None and self.api(self.slot, c.byref(state)) == 0
        if not self.in_car:
            self.slot = None
            self.status = 'Gamepad bağlantısı yok'
            return None
        self.status = 'Gamepad'
        return dict(time=now, values=(state.pad.lt/255, state.pad.rt/255), context=('device', self.slot))


class PedalHistory:
    def __init__(self, seconds=8):
        self.seconds = seconds
        self.lock = threading.Lock()
        self.samples = deque(maxlen=4096)
        self.context = None
        self.segment = 0
        self.broken = False
        self.version = 0

    def add(self, frame):
        with self.lock:
            if frame is None:
                self.broken = True
                return
            stamp, values = frame['time'], frame['values']
            if (not math.isfinite(stamp) or len(values) != 2 or
                    not all(math.isfinite(v) and 0 <= v <= 1 for v in values)):
                self.broken = True
                return
            changed = frame['context'] != self.context
            if self.samples and not changed and stamp < self.samples[-1][0]:
                if self.samples[-1][0]-stamp <= .25:
                    return  # Interpolated scoring clock correction, not restart.
                changed = True
            if changed:
                self.samples.clear()
                self.context = frame['context']
                self.broken = True
            if self.samples and stamp == self.samples[-1][0]:
                return  # Do not invent extra points between game samples.
            if self.broken or (self.samples and stamp-self.samples[-1][0] > .25):
                self.segment += 1
            self.broken = False
            row = (stamp, *values, self.segment)
            # Keep the beginning/end of a constant plateau. Peaks and release
            # edges stay intact while idle/flat traces need only two points.
            if len(self.samples) >= 2 and self.samples[-2][1:] == self.samples[-1][1:] == row[1:]:
                self.samples[-1] = row
            else:
                self.samples.append(row)
            while len(self.samples) > 1 and self.samples[1][0] < stamp-self.seconds:
                self.samples.popleft()
            self.version += 1

    def snapshot(self):
        with self.lock:
            return self.version, tuple(self.samples)


def graph_points(samples, channel, left=12, right=248, top=12, bottom=86, seconds=8):
    """At most two extrema per pixel column, preserving narrow input pulses.

    Output separates missing-data segments; no line is drawn across a gap.
    Values are raw (0..1), never temporally filtered or spline-overshot.
    """
    if not samples:
        return []
    start = samples[-1][0]-seconds
    groups = []
    for row in samples:
        if not groups or groups[-1][0][3] != row[3]:
            groups.append([])
        groups[-1].append(row)
    result = []
    for rows in groups:
        if rows[-1][0] < start:
            continue
        buckets = {}
        for i, row in enumerate(rows):
            x = max(left, min(right, left+(row[0]-start)/seconds*(right-left)))
            bucket = buckets.setdefault(int(x), [i, i])
            if row[channel] < rows[bucket[0]][channel]:
                bucket[0] = i
            if row[channel] > rows[bucket[1]][channel]:
                bucket[1] = i
        selected = {0, len(rows)-1}
        selected.update(i for pair in buckets.values() for i in pair)
        points = []
        for i in sorted(selected):
            row = rows[i]
            x = max(left, min(right, left+(row[0]-start)/seconds*(right-left)))
            y = bottom-row[channel]*(bottom-top)
            if len(points) >= 4 and y == points[-1] == points[-3]:
                points[-2:] = (x, y)
            else:
                points.extend((x, y))
        if len(points) == 2:
            points += [points[0]-.01, points[1]]
        result.append(points)
    return result
