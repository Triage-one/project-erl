"""Compact read-only scoring data and presentation for the standings HUD."""
import ctypes as c
import math
import struct

from rfactor_telemetry import (RFactorPedals, SNAPSHOT_SIZE, FULL_SNAPSHOT_SIZE,
                               VEHICLE_OFFSET, VEHICLE_SIZE, decode_ansi, decode_pedals)

ROW_SIZE = 204  # Scoring prefix only; skip position/velocity/orientation.


def session_label(session):
    # rFactor 1 session IDs (not rFactor 2's expanded session range).
    return {0: 'TEST', 1: 'PRACTICE', 2: 'PRACTICE', 3: 'PRACTICE',
            4: 'PRACTICE', 5: 'QUALY', 6: 'WARMUP', 7: 'YARIŞ'}.get(session, 'SEANS')


def positive_time(value):
    return value if math.isfinite(value) and value > 0 else None


def session_progress(frame):
    parts = []
    remaining = frame.get('remaining')
    if remaining is not None:
        seconds = math.ceil(remaining)
        minutes, seconds = divmod(seconds, 60)
        hours, minutes = divmod(minutes, 60)
        parts.append(f'{hours}:{minutes:02d}:{seconds:02d}' if hours else f'{minutes:02d}:{seconds:02d}')
    total = frame.get('max_laps')
    if total is not None:
        current = frame.get('current_lap')
        parts.append(f'TUR {current}/{total}' if current is not None else f'{total} TUR')
    return ' · '.join(parts)


def decode_standings(data):
    _, stamp = decode_pedals(data)
    if not data[618]:
        return None, stamp
    count = struct.unpack_from('<i', data, 607)[0]
    if not 0 <= count <= 128 or len(data) != SNAPSHOT_SIZE+count*ROW_SIZE:
        raise ValueError('Eksik veya gecersiz siralama verisi')
    session = struct.unpack_from('<i', data, 587)[0]
    clock, end, max_laps = struct.unpack_from('<ffi', data, 591)
    remaining = max(0, end-clock) if math.isfinite(clock) and math.isfinite(end) and end > 0 else None
    # Unlimited sessions use a large integer sentinel for the lap limit.
    max_laps = max_laps if 0 < max_laps < 100000 else None
    current_lap = None
    rows = []
    for index in range(count):
        at = SNAPSHOT_SIZE+index*ROW_SIZE
        def f(relative):
            return struct.unpack_from('<f', data, at+relative)[0]
        name = decode_ansi(data[at:at+32].split(b'\0', 1)[0])
        if not name or not data[at+151]:
            continue
        if data[at+148] == 1:
            completed = struct.unpack_from('<h', data, at+96)[0]
            if completed >= 0:
                current_lap = min(completed+1, max_laps) if max_laps else completed+1
        rows.append(dict(name=name, place=data[at+151], player=data[at+148] == 1,
                         best=positive_time(f(120)), last=positive_time(f(132)),
                         total_laps=struct.unpack_from('<h', data, at+96)[0],
                         behind=f(192), laps=struct.unpack_from('<i', data, at+196)[0]))  # time/laps behind leader
    rows.sort(key=lambda row: row['place'])
    return dict(session=session, race=session == 7, rows=rows, remaining=remaining,
                max_laps=max_laps, current_lap=current_lap), stamp


class RFactorStandingsTelemetry(RFactorPedals):
    snapshot_size = FULL_SNAPSHOT_SIZE

    def __init__(self):
        super().__init__()
        self.cached_bytes = self.cached_decoded = None

    def copy_snapshot(self, pointer):
        header = c.string_at(pointer, SNAPSHOT_SIZE)
        count = struct.unpack_from('<i', header, 607)[0]
        if not header[618] or not 0 <= count <= 128:
            return header
        return header+b''.join(c.string_at(pointer+VEHICLE_OFFSET+i*VEHICLE_SIZE, ROW_SIZE)
                               for i in range(count))

    def decode(self, data):
        if data != self.cached_bytes:
            result = decode_standings(data)
            self.cached_bytes, self.cached_decoded = data, result
        frame, stamp = self.cached_decoded
        if frame is None:
            return None, stamp
        has_player = any(row['player'] for row in frame['rows'])
        return self._hold_scoring_frame(frame, has_player), stamp


def lap_text(value):
    if value is None:
        return '--:--.---'
    milliseconds = round(value*1000)
    minutes, remainder = divmod(milliseconds, 60000)
    return f'{minutes}:{remainder//1000:02d}.{remainder%1000:03d}'


def display_rows(frame, maximum=6):
    rows = frame['rows']
    own = next((row for row in rows if row['player']), None)
    # Use actual places: a temporarily missing row must not pull a driver
    # three or more places away into the player's neighbourhood.
    selected = [row for row in rows if row['place'] == 1 or
                (own is not None and abs(row['place']-own['place']) <= 2)]
    if maximum is not None and len(selected) > maximum:
        if own is None:
            selected = selected[:maximum]
        else:
            leader = selected[0] if selected and selected[0]['place'] == 1 and not selected[0]['player'] else None
            if leader is not None and maximum > 1:
                rest = [row for row in selected if row is not leader]
                own_idx = next((i for i, row in enumerate(rest) if row['player']), 0)
                slots = maximum - 1
                start = min(max(0, own_idx - slots // 2), max(0, len(rest) - slots))
                selected = [leader] + rest[start:start + slots]
            else:
                own_idx = next((i for i, row in enumerate(selected) if row['player']), 0)
                start = min(max(0, own_idx - maximum // 2), max(0, len(selected) - maximum))
                selected = selected[start:start + maximum]
    # Whole field, so the purple lap is right even when its owner is not shown.
    fastest = min((row['best'] for row in rows if row['best'] is not None), default=None)
    def mark(value, best):
        if value is None:
            return None
        if value == fastest:
            return 'purple'  # session fastest lap
        return 'green' if value == best else None  # latest lap is a personal best
    result = []
    for row in selected:
        difference = '--'
        if row['player']:
            difference = '\u2014'
        elif own is not None:
            # Drivers ahead are + (red), drivers behind are - (green).
            if frame['race']:
                laps = own['laps']-row['laps']  # field is laps behind the leader
                if laps:
                    difference = f'{laps:+d} L'
                elif all(math.isfinite(r['behind']) and r['behind'] >= 0 for r in (row, own)):
                    if own['behind'] == 0 and row['behind'] == 0:
                        difference = '--'
                    else:
                        gap = own['behind']-row['behind']
                        difference = '0.0' if abs(gap) < 0.05 else f'{gap:+.1f}'
            elif row['best'] is not None and own['best'] is not None:
                difference = f"{own['best']-row['best']:+.3f}"
        last, best = row['last'], row['best']
        if frame['race']:
            # Race: both columns turn green together while the last lap is the best.
            result.append((str(row['place']), row['name'], lap_text(last), difference, row['player'],
                           mark(last, best), lap_text(best), mark(best, last)))
        else:
            # The best column turns green while the latest lap is still that best.
            # The extra column is the driver's completed laps in practice/qualy/test.
            laps = str(row['total_laps']) if row['total_laps'] >= 0 else '--'
            result.append((str(row['place']), row['name'], lap_text(best), difference, row['player'],
                           mark(best, last), laps, None))
    return result
