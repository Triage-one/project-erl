"""Recover session fastest lap and persist all-time Track+Car PB curves."""
import json
import math
from pathlib import Path
import re

from game_config import atomic_write_text, state_read_paths, write_state_text
from plugin_recordings import SparseFrames, plugin_recordings
from track_geometry import project

CACHE = Path(__file__).parent/'runtime'/'delta-reference.json'
PB_DIR = Path(__file__).parent/'runtime'/'pb'

_RESERVED_WIN_NAMES = {
    'con', 'prn', 'aux', 'nul',
    'com1', 'com2', 'com3', 'com4', 'com5', 'com6', 'com7', 'com8', 'com9',
    'lpt1', 'lpt2', 'lpt3', 'lpt4', 'lpt5', 'lpt6', 'lpt7', 'lpt8', 'lpt9',
}


def sanitize_id(text, max_len=60):
    """Turn a track or vehicle name into a safe Windows filename component."""
    cleaned = re.sub(r'[^A-Za-z0-9-]+', '_', str(text or '').strip())
    cleaned = re.sub(r'_+', '_', cleaned).strip('_.')
    if not cleaned:
        cleaned = 'unknown'
    if len(cleaned) > max_len:
        cleaned = cleaned[:max_len].rstrip('_.') or 'unknown'
    if cleaned.lower() in _RESERVED_WIN_NAMES:
        cleaned = f'_{cleaned}'
    return cleaned


def pb_path(track, vehicle, pb_dir=PB_DIR, track_length=None):
    if isinstance(track_length, (int, float)) and math.isfinite(track_length) and track_length > 0:
        return Path(pb_dir)/f'{sanitize_id(track)}__{round(track_length)}m__{sanitize_id(vehicle)}.json'
    return Path(pb_dir)/f'{sanitize_id(track)}__{sanitize_id(vehicle)}.json'


def _valid_samples_and_sectors(record):
    samples = record['samples']
    sectors = record['sectors']
    if not isinstance(sectors, dict) or any(v is not None and
            (not isinstance(v, (int, float)) or not math.isfinite(v) or v <= 0) for v in sectors.values()):
        return False
    if {int(k) for k in sectors} != {1, 2, 3}:
        return False
    return (isinstance(samples, list) and len(samples) >= 4 and len(samples) <= 50000 and
            len(samples[0]) == 2 and abs(samples[0][0]) < .001 and abs(samples[0][1]) < .001 and
            abs(samples[-1][0]-record['length']) < 1.0 and
            abs(samples[-1][1]-record['duration']) < .05 and
            all(len(row) == 2 and isinstance(row[0], (int, float)) and isinstance(row[1], (int, float)) and
                math.isfinite(row[0]) and math.isfinite(row[1]) and
                0 <= row[0] <= record['length']+.001 and 0 <= row[1] <= record['duration']+.001
                for row in samples) and
            all(b[0] > a[0] and b[1] >= a[1] for a, b in zip(samples, samples[1:])))


def valid_pb(record, track, vehicle, track_length=None):
    if not isinstance(record, dict):
        return False
    try:
        rec_track = record.get('track')
        rec_vehicle = record.get('vehicle')
        if rec_track is None or rec_vehicle is None:
            ctx = record.get('context')
            if isinstance(ctx, list) and len(ctx) >= 2:
                rec_track, rec_vehicle = ctx[0], ctx[1]
        if (str(rec_track or '').strip().casefold() != str(track or '').strip().casefold() or
                str(rec_vehicle or '').strip().casefold() != str(vehicle or '').strip().casefold()):
            return False
        if (not all(isinstance(record.get(k), (int, float)) and math.isfinite(record[k])
                    for k in ('duration', 'length')) or
                record['duration'] <= 0 or record['length'] <= 0):
            return False
        if (isinstance(track_length, (int, float)) and math.isfinite(track_length) and
                track_length > 0 and abs(record['length']-track_length) > max(10.0, track_length*.02)):
            return False
        return _valid_samples_and_sectors(record)
    except (KeyError, TypeError, ValueError, IndexError):
        return False


def recovery_key(frame, source):
    best = frame.get('best_lap_time')
    if not isinstance(best, (int, float)) or not math.isfinite(best) or best <= 0:
        return target_key(frame, source)
    return (frame['track'], frame['vehicle'], frame['session'], frame['lap']-1,
            frame['lap_start'], best, source, 'best-time')


def _scoring_synced(frame):
    if frame.get('scoring_lap', frame['lap']) == frame['lap']:
        return True
    scoring_start = frame.get('scoring_lap_start')
    return (isinstance(scoring_start, (int, float)) and math.isfinite(scoring_start) and
            abs(scoring_start - frame['lap_start']) <= .05)


def target_key(frame, source):
    duration = frame.get('last_lap_time')
    if not isinstance(duration, (int, float)) or not math.isfinite(duration) or duration <= 0:
        return None
    if not _scoring_synced(frame):
        return None
    return (frame['track'], frame['vehicle'], frame['session'], frame['lap']-1,
            frame['lap_start'], duration, source)


def valid_for(record, frame, source):
    if not isinstance(record, dict):
        return False
    try:
        key = target_key(frame, source)
        # The checkpoint proves this is the same running session, even when
        # the fastest lap is several laps older than the last completed lap.
        checkpoint = record.get('checkpoint',
                                [record['lap'], record['start']+record['duration'], record['duration']])
        if (key is None or tuple(record['context']) != key[:3] or
                not 0 <= record['lap'] <= key[3] or
                not all(isinstance(record[k], (int, float)) and math.isfinite(record[k])
                        for k in ('duration', 'start', 'length')) or
                record['duration'] <= 0 or record['length'] <= 0 or
                record['start']+record['duration'] > key[4]+.05 or
                len(checkpoint) != 3 or checkpoint[0] != key[3] or
                not all(isinstance(v, (int, float)) and math.isfinite(v) for v in checkpoint) or
                abs(checkpoint[1]-key[4]) > .05 or abs(checkpoint[2]-key[5]) > .05 or
                record['source'] != source or
                abs(record['length']-frame['track_length']) > 1):
            return False
        samples = record['samples']
        sectors = record['sectors']
        if not isinstance(sectors, dict) or any(v is not None and
                (not isinstance(v, (int, float)) or not math.isfinite(v) or v <= 0) for v in sectors.values()):
            return False
        if {int(k) for k in sectors} != {1, 2, 3}:
            return False
        return (len(samples) >= 4 and len(samples) <= 50000 and samples[0] == [0, 0] and
                abs(samples[-1][0]-record['length']) < .001 and
                abs(samples[-1][1]-record['duration']) < .001 and
                all(math.isfinite(d) and math.isfinite(t) and 0 <= d <= record['length'] and
                    0 <= t <= record['duration'] for d, t in samples) and
                all(b[0] > a[0] and b[1] >= a[1] for a, b in zip(samples, samples[1:])))
    except (KeyError, TypeError, ValueError, IndexError):
        return False


def install_reference(model, record, is_pb=False):
    model.best_time = float(record['duration'])
    model.reference = [(float(row[0]), float(row[1])) for row in record['samples']]
    model.distances = [row[0] for row in model.reference]
    model.reference_lap = record.get('lap')
    model.reference_start = record.get('start')
    model.reference_length = float(record['length'])
    model.reference_sf_offset = float(record.get('sf_offset', 0.0) or 0.0)
    sectors = record.get('sectors') or {1: None, 2: None, 3: None}
    model.reference_sectors = {int(k): v for k, v in sectors.items()}
    model.reference_source = 'all-time-pb' if is_pb else 'session-best'
    model.reference_version += 1


def _decimate_samples(reference):
    samples = [[0.0, 0.0]]
    for d, t in reference[1:-1]:
        if d-samples[-1][0] >= 1.0:
            samples.append([float(d), float(t)])
    last_d, last_t = float(reference[-1][0]), float(reference[-1][1])
    if last_d > samples[-1][0]:
        samples.append([last_d, last_t])
    else:
        samples[-1] = [last_d, last_t]
    return samples


def _write_atomic(path, payload):
    try:
        return atomic_write_text(path, payload)
    except OSError:
        return None


class ReferenceStore:
    def __init__(self, path=CACHE, pb_dir=PB_DIR):
        self.path = Path(path)
        self.pb_dir = Path(pb_dir)

    def load(self, frame, source):
        candidates = state_read_paths(self.path) if self.path == CACHE else (self.path,)
        for candidate in candidates:
            try:
                record = json.loads(candidate.read_text(encoding='utf-8'))
                if valid_for(record, frame, source):
                    return record
            except (OSError, ValueError):
                continue
        return None

    def load_best(self, frame, source):
        """Restore a real curve when pit/out laps cleared the last-lap timing."""
        candidates = state_read_paths(self.path) if self.path == CACHE else (self.path,)
        for candidate in candidates:
            try:
                record = json.loads(candidate.read_text(encoding='utf-8'))
                if not isinstance(record, dict):
                    continue
                best = frame.get('best_lap_time')
                if (not isinstance(best, (int, float)) or not math.isfinite(best) or best <= 0 or
                        abs(record['duration']-best) > .001 or record.get('mode') != 'session-best'):
                    continue
                checkpoint = record.get('checkpoint',
                                        [record['lap'], record['start']+record['duration'], record['duration']])
                if (not _scoring_synced(frame) or
                        frame['lap'] <= checkpoint[0] or frame['lap_start'] < checkpoint[1]-.05 or
                        frame['time'] < checkpoint[1]):
                    continue
                # Reuse the full curve/context/source/length validation at the
                # saved checkpoint. The live best time supplies the extra anchor.
                anchor = dict(frame, lap=checkpoint[0]+1, lap_start=checkpoint[1],
                              last_lap_time=checkpoint[2], scoring_lap=checkpoint[0]+1)
                if valid_for(record, anchor, source):
                    return record
            except (OSError, ValueError, KeyError, TypeError, IndexError, AttributeError):
                continue
        return None

    def load_pb(self, track, vehicle, track_length=None):
        """Load the fastest saved All-Time Track+Car PB curve, if valid."""
        if not track or not vehicle:
            return None
        targets = []
        if isinstance(track_length, (int, float)) and math.isfinite(track_length) and track_length > 0:
            targets.append(pb_path(track, vehicle, self.pb_dir, track_length))
        targets.append(pb_path(track, vehicle, self.pb_dir, None))
        candidates = []
        for target in targets:
            candidates.extend(state_read_paths(target) if self.pb_dir == PB_DIR else (target,))
        best = None
        for candidate in candidates:
            try:
                record = json.loads(candidate.read_text(encoding='utf-8'))
                if valid_pb(record, track, vehicle, track_length):
                    if best is None or record['duration'] < best['duration']:
                        best = record
            except (OSError, ValueError, TypeError):
                continue
        return best

    def save_pb(self, model, source):
        """Persist All-Time Track+Car PB when no PB exists or the new lap is faster."""
        if not model.reference or not model.context or len(model.context) < 2:
            return False, None
        length = model.reference_length
        if not isinstance(length, (int, float)) or not math.isfinite(length) or length <= 0:
            length = float(model.reference[-1][0])
        duration = model.best_time
        if not isinstance(duration, (int, float)) or not math.isfinite(duration) or duration <= 0:
            return False, None
        track, vehicle = model.context[0], model.context[1]
        if not track or not vehicle:
            return False, None
        existing = self.load_pb(track, vehicle, length)
        if existing is not None and existing['duration'] <= duration + 1e-6:
            return False, None
        samples = _decimate_samples(model.reference)
        sectors = model.reference_sectors if isinstance(model.reference_sectors, dict) else {1: None, 2: None, 3: None}
        sectors = {1: sectors.get(1), 2: sectors.get(2), 3: sectors.get(3)}
        record = dict(
            track=track,
            vehicle=vehicle,
            context=list(model.context),
            lap=model.reference_lap,
            start=model.reference_start,
            duration=float(duration),
            length=float(length),
            source=source,
            sf_offset=float(getattr(model, 'reference_sf_offset', 0.0) or 0.0),
            sectors=sectors,
            samples=samples,
            mode='all-time-pb',
        )
        payload = json.dumps(record, separators=(',', ':'))
        target = pb_path(track, vehicle, self.pb_dir, length)
        if self.pb_dir == PB_DIR:
            try:
                written = write_state_text(target, payload)
                return True, written
            except OSError:
                return False, None
        written = _write_atomic(target, payload)
        return (written is not None), written

    def save(self, model, source):
        if not model.reference:
            return False
        length = model.reference_length
        if not isinstance(length, (int, float)) or not math.isfinite(length) or length <= 0:
            length = float(model.reference[-1][0])
        if length <= 0 or not model.context:
            return False
        samples = _decimate_samples(model.reference)
        sectors = model.reference_sectors if isinstance(model.reference_sectors, dict) else {1: None, 2: None, 3: None}
        sectors = {1: sectors.get(1), 2: sectors.get(2), 3: sectors.get(3)}
        record = dict(context=list(model.context), lap=model.reference_lap,
                      start=model.reference_start, duration=model.best_time,
                      length=length, source=source,
                      sf_offset=float(getattr(model, 'reference_sf_offset', 0.0) or 0.0),
                      sectors=sectors, samples=samples)
        checkpoint = target_key(model.previous, source) if model.previous else None
        if checkpoint is not None:
            record['checkpoint'] = list(checkpoint[3:6])
        record['mode'] = 'session-best'
        payload = json.dumps(record, separators=(',', ':'))
        if self.path == CACHE:
            try:
                write_state_text(self.path, payload)
                return True
            except OSError:
                return False  # A read-only cache must not interrupt live driving.
        return _write_atomic(self.path, payload) is not None


def recover_journal(frame, source, stop, paths=None, sf_offset=0.0):
    key = target_key(frame, source)
    if key is None:
        return None
    # Only the live AppData journal: the archive holds finished game runs.
    raw_paths = list(plugin_recordings(archived=False) if paths is None else paths)
    dated = []
    for path in raw_paths:
        try:
            dated.append((path.stat().st_mtime, path))
        except OSError:
            continue
    dated.sort(key=lambda item: item[0], reverse=True)
    paths = [path for _, path in dated]

    def curve(rows, duration, lap, start):
        """Only a fully observed lap can compete for the session best."""
        length = frame.get('track_length')
        if not isinstance(length, (int, float)) or not math.isfinite(length) or length <= 0:
            return None
        lap_offset = float(sf_offset or 0.0)
        if lap_offset == 0.0 and length > 300.0 and rows:
            for row in rows:
                if row.get('in_pits'):
                    continue
                el0 = row['time'] - row['lap_start']
                if 0.0 <= el0 <= 0.15:
                    try:
                        d0 = project(row['track'], row, length) if source == 'world-aiw' else row['distance']
                    except (ValueError, OSError, KeyError, TypeError, OverflowError):
                        d0 = row['distance']
                    if isinstance(d0, (int, float)) and math.isfinite(d0):
                        d0_mod = d0 % length
                        if min(d0_mod, length - d0_mod) > 40.0:
                            lap_offset = d0_mod
                    break
        samples, last_clock = [[0, 0]], None
        for i, row in enumerate(rows):
            if i % 256 == 0 and stop.is_set():
                return None
            elapsed = row['time']-row['lap_start']
            if row.get('in_pits'):
                return None
            if not math.isfinite(elapsed) or elapsed < 0 or elapsed >= duration:
                continue
            if last_clock is None and elapsed > .5:
                return None
            if last_clock is not None:
                if elapsed < last_clock:
                    continue
                if elapsed-last_clock > .5:
                    return None
            last_clock = elapsed
            try:
                d = project(row['track'], row, length) if source == 'world-aiw' else row['distance']
            except (ValueError, OSError, KeyError, TypeError, OverflowError):
                d = row['distance']
            if not math.isfinite(d):
                continue
            if lap_offset > 0.0 and length > 300.0:
                d = (d - lap_offset) % length
            if len(samples) == 1 and d > length - 250.0 and elapsed <= 1.5:
                d = 0.0
            if d < 0 or d >= length:
                continue
            if len(samples) == 1 and (d > 150 or elapsed > 2):
                continue
            if d < samples[-1][0]-50:
                return None
            if d-samples[-1][0] >= 1:
                samples.append([d, elapsed])
        if (len(samples) < 4 or last_clock is None or
                duration-last_clock > 1 or samples[-1][0] < length-150):
            return None
        samples.append([length, duration])
        # Native journals do not always contain sector channels. Unknown
        # sectors stay unknown instead of borrowing a different lap's splits.
        first, second = rows[-1].get('sector1'), rows[-1].get('sector2')
        if lap == key[3]:
            first, second = frame.get('last_sector1'), frame.get('last_sector2')
        from lap_delta import sector_times
        record = dict(context=list(key[:3]), lap=lap, start=start,
                      duration=duration, length=length, source=source,
                      sf_offset=lap_offset,
                      sectors=sector_times(first, second, duration), samples=samples,
                      checkpoint=list(key[3:6]), mode='session-best')
        return record if valid_for(record, frame, source) else None

    for path in paths[:3]:
        if stop.is_set():
            return None
        rows = []
        best = None
        anchored = False

        def finish(lap, start, duration):
            nonlocal best, anchored
            if lap == key[3] and abs(start+duration-key[4]) <= .05 and abs(duration-key[5]) <= .05:
                anchored = True
            candidate = curve(rows, duration, lap, start)
            if candidate is not None and (best is None or candidate['duration'] < best['duration']):
                best = candidate

        try:
            sparse = SparseFrames()
            with path.open('rb') as stream:
                # Scan on the recovery worker, retaining just one active lap
                # and the best curve. The best may be near the session start.
                for i, line in enumerate(stream):
                    if i % 256 == 0 and stop.is_set():
                        return None
                    try:
                        parsed = json.loads(line)
                        if not isinstance(parsed, dict):
                            continue
                        event = sparse.apply(parsed)
                        if not isinstance(event, dict):
                            continue
                        data = event.get('data')
                        if (event.get('kind') == 'break' or
                                (event.get('kind') == 'stint_end' and isinstance(data, dict) and
                                 data.get('reason') in
                                 ('session_change', 'session_end', 'game_shutdown'))):
                            rows, best, anchored = [], None, False
                            continue
                        if event.get('kind') in ('data_gap', 'stint_end'):
                            rows = []
                            continue
                        if event.get('kind') != 'frame' or not isinstance(data, dict):
                            continue
                        row = data
                        if tuple(row.get(k) for k in ('track', 'vehicle', 'session')) != key[:3]:
                            rows, best, anchored = [], None, False
                            continue
                        if not all(isinstance(row.get(k), (int, float)) and math.isfinite(row[k])
                                   for k in ('time', 'lap_start', 'lap', 'distance')):
                            rows = []
                            continue
                        if rows:
                            previous = rows[-1]
                            if row['lap'] < previous['lap'] or row['lap_start'] < previous['lap_start']-.25:
                                rows, best, anchored = [], None, False
                            elif row['lap'] != previous['lap'] or row['lap_start'] != previous['lap_start']:
                                if row['lap'] == previous['lap']+1 and row['lap_start'] > previous['lap_start']:
                                    finish(previous['lap'], previous['lap_start'], row['lap_start']-previous['lap_start'])
                                rows = []
                        rows.append(row)
                    except (ValueError, KeyError, TypeError, AttributeError):
                        continue
        except OSError:
            continue
        if rows and rows[-1]['lap'] == key[3] and abs(rows[-1]['lap_start']+key[5]-key[4]) <= .05:
            try:
                finish(key[3], rows[-1]['lap_start'], key[5])
            except (ValueError, KeyError, TypeError, AttributeError):
                pass
        if anchored and best is not None:
            return best
    return None
