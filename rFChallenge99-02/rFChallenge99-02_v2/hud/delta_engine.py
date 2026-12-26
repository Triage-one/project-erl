"""Track every acquired frame independently of HUD focus and refresh rate."""
from dataclasses import dataclass
import math
import queue
import threading
import time

from delta_reference import ReferenceStore, target_key, recovery_key, valid_for, install_reference, recover_journal
from delta_runtime import debug_log
from track_geometry import project, track_path


def _circular_diff(a, b, length):
    if length > 0:
        return min((a - b) % length, (b - a) % length)
    return abs(a - b)


def _align_distance(raw_dist, sf_offset, length):
    if (sf_offset > 0.0 and length > 300.0 and
            isinstance(raw_dist, (int, float)) and math.isfinite(raw_dist)):
        return (raw_dist - sf_offset) % length
    return raw_dist


@dataclass(frozen=True)
class DeltaState:
    delta: object
    context: object
    reference_version: int
    lap: object
    start: object
    sector_result: object
    collecting: bool = False
    has_reference: bool = False


class DeltaEngine:
    MAX_CLOCK_GATE_S = 0.5

    def __init__(self, model, store=None, log=None):
        self.model = model
        self.store = store if store is not None else ReferenceStore()
        self.log = log if log is not None else debug_log.log
        if getattr(self.model, 'log', None) is None:
            self.model.log = self.log
        self.lock = threading.RLock()
        self.stop = threading.Event()
        self.results = queue.SimpleQueue()
        self.recovery = None
        self.requested = None
        self.retry_at = 0
        self.attempts = 0
        self.suppress_recovery = False
        self.modes = {}
        self.mode_retry_at = {}
        self.sf_offsets = {}
        self._last_raw_state = None
        self.source = 'scoring'
        self.previous_input = None
        self.clock_gate = False
        self.clock_gate_until = 0.0
        self.saved_checkpoint = None
        self.pb_checked_key = None
        self._project_fallback_logged = set()
        self._last_error_logged = None
        self.state = DeltaState(None, None, 0, None, None, None, False, False)
        self._emit('startup: DeltaEngine initialized')

    def _emit(self, message):
        if callable(self.log):
            try:
                self.log(message)
            except Exception:
                pass

    def log_feed_error(self, exc):
        summary = f'{type(exc).__name__}: {exc}'
        if summary != self._last_error_logged:
            self._last_error_logged = summary
            self._emit(f'feed_error: {summary}')

    @staticmethod
    def _pick_time_lap(frame, orig_dist):
        """Choose a consistent (time, lap_start, lap) pair without dropping boundary frames."""
        t = frame.get('time')
        if not isinstance(t, (int, float)) or not math.isfinite(t):
            return None
        p_start = frame.get('physics_lap_start')
        s_start = frame.get('scoring_lap_start', frame.get('lap_start'))
        p_ok = isinstance(p_start, (int, float)) and math.isfinite(p_start)
        s_ok = isinstance(s_start, (int, float)) and math.isfinite(s_start)

        scoring_lap = frame.get('scoring_lap', frame.get('lap'))
        physics_lap = frame.get('physics_lap', scoring_lap)
        frame['scoring_lap'] = scoring_lap
        if s_ok:
            frame['scoring_lap_start'] = s_start

        length = frame.get('track_length')
        has_len = isinstance(length, (int, float)) and math.isfinite(length) and length > 0
        dist_wrapped = has_len and isinstance(orig_dist, (int, float)) and math.isfinite(orig_dist) and orig_dist < 0.5*length

        # 1. Prefer physics_lap_start when 0 <= time - physics_lap_start < 600.
        if p_ok and 0.0 <= t - p_start < 600.0:
            frame['lap_start'] = p_start
            frame['lap'] = physics_lap
            return frame

        # 2. If physics just crossed S/F slightly ahead of scoring clock (-1.0 <= t - p_start < 0)
        #    and distance already wrapped onto the new lap, clamp elapsed = 0.0 on the new lap.
        if (p_ok and -1.0 <= t - p_start < 0.0 and
                (not s_ok or not (0.0 <= t - s_start < 600.0) or (p_start > s_start + 10.0 and dist_wrapped))):
            frame['lap_start'] = p_start
            frame['lap'] = physics_lap
            frame['time'] = p_start
            return frame

        # 3. Fall back to scoring_lap_start when 0 <= time - scoring_lap_start < 600.
        if s_ok and 0.0 <= t - s_start < 600.0:
            frame['lap_start'] = s_start
            frame['lap'] = scoring_lap
            return frame

        # 4. Clamp slightly negative elapsed (-1.0 <= t - start < 0) to 0.0 instead of dropping.
        if p_ok and -1.0 <= t - p_start < 0.0:
            frame['lap_start'] = p_start
            frame['lap'] = physics_lap
            frame['time'] = p_start
            return frame
        if s_ok and -1.0 <= t - s_start < 0.0:
            frame['lap_start'] = s_start
            frame['lap'] = scoring_lap
            frame['time'] = s_start
            return frame

        # 5. Long lap (>= 600s) or unusual clock offset fallback.
        if p_ok and t >= p_start:
            frame['lap_start'] = p_start
            frame['lap'] = physics_lap
            return frame
        if s_ok and t >= s_start:
            frame['lap_start'] = s_start
            frame['lap'] = scoring_lap
            return frame
        return None

    def prepare(self, original):
        if original is None:
            return None
        age = original.get('scoring_age', 0)
        if not math.isfinite(age) or age > 1.5:
            return None  # Extrapolation from a paused scoring packet is stale.
        now = time.monotonic()
        if 'scoring_age' in original:
            previous = self.previous_input
            self.previous_input = original
            if previous is not None:
                same_epoch = (all(original[k] == previous[k] for k in ('track', 'vehicle', 'session')) and
                              original.get('physics_lap', original['lap']) == previous.get('physics_lap', previous['lap']) and
                              original.get('scoring_lap', original['lap']) == previous.get('scoring_lap', previous['lap']) and
                              abs(original.get('physics_lap_start', original['lap_start']) -
                                  previous.get('physics_lap_start', previous['lap_start'])) <= 0.5)
                jump = original['time']-previous['time']
                fresh_scoring = age < previous.get('scoring_age', age)-.02
                if same_epoch and not self.clock_gate and (jump > 2 or (jump < -.25 and not fresh_scoring)):
                    self.clock_gate = True
                    self.clock_gate_until = now + self.MAX_CLOCK_GATE_S
                    self._emit(f'clock_gate: enter jump={jump:.3f}s')
                    return None
                if self.clock_gate:
                    # Never block forever: release on new epoch, fresh scoring, or 0.5s timeout.
                    if not same_epoch or fresh_scoring or now >= self.clock_gate_until:
                        reason = 'epoch' if not same_epoch else ('fresh' if fresh_scoring else 'timeout_0.5s')
                        self.clock_gate = False
                        self._emit(f'clock_gate: release reason={reason}')
                    else:
                        return None

        frame = dict(original)
        orig_dist = original.get('distance')
        track = frame['track']
        track_length = frame.get('track_length')
        length = track_length if isinstance(track_length, (int, float)) and math.isfinite(track_length) and track_length > 0 else 0
        mode_key = (track, round(length) if length > 0 else None)
        raw_dist = orig_dist

        if all(k in frame and isinstance(frame[k], (int, float)) and math.isfinite(frame[k]) for k in ('x', 'y', 'z')):
            mode = self.modes.get(mode_key)
            if mode is None or (mode == 'scoring' and now >= self.mode_retry_at.get(mode_key, float('inf'))):
                try:
                    track_path(track, track_length)
                    self.modes[mode_key] = 'world-aiw'
                    self.mode_retry_at.pop(mode_key, None)
                    if mode != 'world-aiw':
                        self._emit(f'mode: track="{track}" len={length:.1f} source=world-aiw')
                except OSError as exc:
                    self.modes[mode_key] = 'scoring'
                    self.mode_retry_at[mode_key] = now+5
                    if mode is None:
                        self._emit(f'mode: track="{track}" len={length:.1f} source=scoring reason=oserror:{exc}')
                except (ValueError, KeyError, TypeError) as exc:
                    self.modes[mode_key] = 'scoring'
                    self.mode_retry_at.pop(mode_key, None)
                    if mode is None:
                        self._emit(f'mode: track="{track}" len={length:.1f} source=scoring reason={type(exc).__name__}')
            self.source = self.modes[mode_key]
            if self.source == 'world-aiw' and not frame.get('in_pits'):
                try:
                    projected = project(track, frame, track_length)
                    if math.isfinite(projected):
                        raw_dist = projected
                except (ValueError, OSError, KeyError, TypeError) as exc:
                    # Never drop frames silently: fall back to native mLapDist immediately.
                    raw_dist = orig_dist
                    log_key = (track, frame.get('lap'))
                    if log_key not in self._project_fallback_logged:
                        self._project_fallback_logged.add(log_key)
                        self._emit(f'project_fallback: track="{track}" lap={frame.get("lap")} err={exc}')
        else:
            if self.source != 'scoring' or mode_key not in self.modes:
                self.modes[mode_key] = 'scoring'
                self._emit(f'mode: track="{track}" len={length:.1f} source=scoring reason=no_xyz')
            self.source = 'scoring'

        known_offset = self.sf_offsets.get(mode_key, 0.0)
        aligned_orig_for_clock = _align_distance(orig_dist, known_offset, length)
        frame = self._pick_time_lap(frame, aligned_orig_for_clock)
        if frame is None:
            return None

        if frame.get('in_pits'):
            self._last_raw_state = None

        # Auto-calibrate sf_offset on a real timing-line crossing so tracks where
        # xfinish != AIW wp_score 0 (e.g. Monza 1998 at ~5473.6m) align cleanly to 0m.
        if (length > 300.0 and not frame.get('in_pits') and
                isinstance(raw_dist, (int, float)) and math.isfinite(raw_dist)):
            ctx = (track, frame.get('vehicle'), frame.get('session'))
            curr_p_lap = frame.get('physics_lap')
            curr_s_lap = frame.get('scoring_lap')
            prev = self._last_raw_state
            if prev is not None and prev['mode_key'] == mode_key and prev['ctx'] == ctx:
                dt = frame['time'] - prev['time']
                lap_inc = frame['lap'] == prev['lap'] + 1
                p_inc = (prev['p_lap'] is not None and curr_p_lap is not None and
                         curr_p_lap == prev['p_lap'] + 1)
                s_inc = (prev['s_lap'] is not None and curr_s_lap is not None and
                         curr_s_lap == prev['s_lap'] + 1)
                elapsed = frame['time'] - frame['lap_start']
                # Require a recent consecutive frame and an actual lap increment (never
                # a bare lap_start jump on a lap-0 race standing start or pit exit).
                if (0.0 < dt <= 0.5 and (lap_inc or p_inc or s_inc) and
                        frame['lap'] >= 1 and -0.5 <= elapsed <= 2.0):
                    crossing_raw = raw_dist % length
                    if 0.0 <= elapsed <= 0.5:
                        step = (crossing_raw - (prev['raw_dist'] % length)) % length
                        if 0.0 < step < 60.0:
                            frac = min(1.0, max(0.0, elapsed / dt))
                            crossing_raw = (crossing_raw - frac * step) % length
                    if min(crossing_raw, length - crossing_raw) <= 40.0:
                        calibrated = 0.0
                    else:
                        calibrated = crossing_raw
                    stale_legacy_ref = (
                        bool(self.model.reference) and
                        mode_key not in self.sf_offsets and
                        _circular_diff(float(getattr(self.model, 'reference_sf_offset', 0.0) or 0.0),
                                       calibrated, length) > 40.0
                    )
                    if (mode_key not in self.sf_offsets or
                            (not self.model.reference and
                             _circular_diff(self.sf_offsets[mode_key], calibrated, length) > 40.0)):
                        prev_offset = self.sf_offsets.get(mode_key, 0.0)
                        self.sf_offsets[mode_key] = calibrated
                        self._emit(
                            f'sf_offset: track="{track}" len={length:.1f} '
                            f'offset={calibrated:.1f} raw={raw_dist:.1f}'
                        )
                        if _circular_diff(calibrated, prev_offset, length) > 40.0:
                            frame['sf_offset_just_calibrated'] = True
                        if stale_legacy_ref:
                            self.model.clear_reference()
                            self._emit(f'sf_offset_cleared_stale_ref: track="{track}" offset={calibrated:.1f}')
            self._last_raw_state = {
                'mode_key': mode_key,
                'ctx': ctx,
                'lap': frame['lap'],
                'p_lap': curr_p_lap,
                's_lap': curr_s_lap,
                'lap_start': frame['lap_start'],
                'raw_dist': raw_dist,
                'time': frame['time'],
            }

        sf_offset = self.sf_offsets.get(mode_key, 0.0)
        frame['_raw_dist'] = raw_dist
        frame['sf_offset'] = sf_offset
        frame['sf_offset_calibrated'] = (mode_key in self.sf_offsets)
        aligned = _align_distance(raw_dist, sf_offset, length)
        if (self.source == 'world-aiw' and not frame.get('in_pits') and
                length > 300.0 and isinstance(aligned, (int, float)) and math.isfinite(aligned)):
            aligned_orig = _align_distance(orig_dist, sf_offset, length)
            if (aligned < 150.0 and
                    isinstance(aligned_orig, (int, float)) and math.isfinite(aligned_orig) and
                    aligned_orig > length - 150.0 and
                    frame['time'] - frame['lap_start'] > 2.0):
                aligned = aligned_orig
        frame['distance'] = aligned
        return frame

    def _apply_record_sf_offset(self, frame, record):
        rec_offset = record.get('sf_offset')
        if not (isinstance(rec_offset, (int, float)) and math.isfinite(rec_offset) and rec_offset > 0.0):
            return
        length = frame.get('track_length') or record.get('length')
        has_len = isinstance(length, (int, float)) and math.isfinite(length) and length > 0
        mode_key = (frame['track'], round(length) if has_len else None)
        if mode_key not in self.sf_offsets:
            self.sf_offsets[mode_key] = float(rec_offset)
            self._emit(f'sf_offset_loaded: track="{frame["track"]}" offset={rec_offset:.1f}')
        offset = self.sf_offsets[mode_key]
        frame['sf_offset'] = offset
        frame['sf_offset_calibrated'] = True
        if has_len and length > 300.0 and '_raw_dist' in frame:
            frame['distance'] = _align_distance(frame['_raw_dist'], offset, length)

    def _maybe_load_pb(self, frame):
        """Auto-load saved All-Time Track+Car PB when starting a session without a reference."""
        if frame is None or self.suppress_recovery or self.model.reference:
            return
        ctx = (frame['track'], frame['vehicle'], frame['session'])
        check_key = (ctx, self.model.reset_count)
        if check_key == self.pb_checked_key:
            return
        self.pb_checked_key = check_key
        record = self.store.load_pb(frame['track'], frame['vehicle'], frame.get('track_length'))
        if record is not None:
            self._apply_record_sf_offset(frame, record)
            install_reference(self.model, record, is_pb=True)
            self._emit(
                f'pb_loaded: track="{frame["track"]}" vehicle="{frame["vehicle"]}" '
                f'dur={record["duration"]:.3f}s samples={len(record["samples"])}'
            )

    def recover(self, frame, source, key):
        record = self.store.load(frame, source)
        if record is None:
            record = self.store.load_best(frame, source)
        # A legacy cache contains only the previous lap. Recover the actual
        # session best before marking it as a session-best cache.
        if (record is None or record.get('mode') != 'session-best' or
                record['duration'] > key[5]):
            recovered = recover_journal(
                frame, source, self.stop,
                sf_offset=float(frame.get('sf_offset', 0.0) or 0.0)
            )
            if recovered is not None and (record is None or recovered['duration'] < record['duration']):
                record = recovered
        if not self.stop.is_set():
            self.results.put((key, record))

    def update(self, original):
        if self.stop.is_set():
            return
        with self.lock:
            frame = self.prepare(original)
            if frame is not None and frame.get('control', 0) != 0:
                self.model.interrupt()
                self.model.status = 'Yapay zeka kontrolü'
                self._last_raw_state = None
                self.previous_input = None
                self.state = DeltaState(None, self.model.context, self.model.reference_version,
                                        None, None, self.model.sector_result, False,
                                        bool(self.model.reference))
                return
            if frame is not None:
                ctx = (frame['track'], frame['vehicle'], frame['session'])
                if self.model.context is None:
                    self.model.context = ctx
                elif self.model.context != ctx:
                    self._emit(f'context_switch: from={self.model.context} to={ctx}')
                    self.model.reset()
                    self.model.context = ctx
                    self.suppress_recovery = False
                    self.requested = None
                    self.attempts = 0
                self._maybe_load_pb(frame)

            version = self.model.reference_version
            # A completed load must survive a stale/transition frame.
            while frame is not None and not self.results.empty():
                key, record = self.results.get()
                if (record is not None and frame is not None and not self.suppress_recovery and
                        recovery_key(frame, self.source) == key and
                        (valid_for(record, frame, self.source) or
                         (key[-1] == 'best-time' and abs(record['duration']-key[5]) <= .001))):
                    if not self.model.reference or record['duration'] < self.model.best_time:
                        self._apply_record_sf_offset(frame, record)
                        install_reference(self.model, record, is_pb=False)
                        self._emit(f'ref_recovered: dur={record["duration"]:.3f}s source={self.source}')
                elif key == self.requested:
                    self.retry_at = time.monotonic()+2

            delta = self.model.update(frame)

            # If a session restart cleared reference during update(), immediately reload PB.
            if frame is not None and not self.model.reference and not self.suppress_recovery:
                self._maybe_load_pb(frame)
                if self.model.reference:
                    delta = self.model.update(frame)

            if self.model.reference_version != version:
                self.suppress_recovery = False
            key = target_key(frame, self.source) if frame is not None else None
            if self.model.reference and (self.model.reference_version != version or
                                         (key is not None and key != self.saved_checkpoint)):
                # Keep delta-reference.json updated only for session-best laps (do not stamp
                # a freshly auto-loaded All-Time PB as mode='session-best').
                saved_ref = False
                if self.model.reference_source == 'session-best':
                    saved_ref = self.store.save(self.model, self.source)
                    self.saved_checkpoint = target_key(self.model.previous, self.source) if self.model.previous else None
                if self.model.reference_version != version:
                    pb_saved, pb_file = self.store.save_pb(self.model, self.source)
                    if pb_saved:
                        self._emit(
                            f'pb_saved: track="{self.model.context[0]}" vehicle="{self.model.context[1]}" '
                            f'dur={self.model.best_time:.3f}s file={pb_file.name if pb_file else "ok"}'
                        )
                    elif saved_ref:
                        self._emit(f'ref_saved: dur={self.model.best_time:.3f}s')

            if frame is not None and not self.suppress_recovery:
                key = recovery_key(frame, self.source)
                missing_faster = key is not None and self.model.best_time is not None and key[5] < self.model.best_time-.001
                needs = not self.model.reference or missing_faster
                retry = key == self.requested and self.attempts < 3 and time.monotonic() >= self.retry_at
                if key is not None and needs and (key != self.requested or retry) and (self.recovery is None or not self.recovery.is_alive()):
                    self.attempts = self.attempts+1 if key == self.requested else 1
                    self.requested = key
                    self.retry_at = time.monotonic()+2
                    self.recovery = threading.Thread(target=self.recover, args=(dict(frame), self.source, key), name='Delta session best', daemon=True)
                    self.recovery.start()
                if needs and key is not None and not self.model.reference:
                    self.model.status = ('Seansın en iyi tur kaydı yükleniyor' if self.recovery is not None and self.recovery.is_alive()
                                         else 'Seans için tam tur kaydı bulunamadı')
            previous = self.model.previous or {}
            self.state = DeltaState(delta, self.model.context, self.model.reference_version,
                                    previous.get('lap'), previous.get('lap_start'),
                                    self.model.sector_result, self.model.collecting,
                                    bool(self.model.reference))

    def snapshot(self):
        with self.lock:
            return self.state

    def reset(self):
        with self.lock:
            self.model.reset()
            self.previous_input = None
            self._last_raw_state = None
            self.clock_gate = False
            self.clock_gate_until = 0.0
            self.suppress_recovery = True
            self.state = DeltaState(None, self.model.context, self.model.reference_version, None, None, None, False, False)

    def close(self):
        self.stop.set()
        with self.lock:
            recovery = self.recovery
        if recovery is not None:
            recovery.join(timeout=1)
