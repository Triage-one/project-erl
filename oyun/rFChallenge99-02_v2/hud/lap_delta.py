"""Live distance-aligned delta and measured sector results for rFactor."""
from bisect import bisect_left
import math


def sector_times(first, second, total):
    """Convert cumulative scoring splits into individual sector durations."""
    f = first if _finite_pos(first) else None
    s = second if _finite_pos(second) else None
    tot = total if _finite_pos(total) else None
    return {
        1: f,
        2: s - f if f is not None and s is not None and s > f else None,
        3: tot - s if s is not None and tot is not None and tot > s else None,
    }


def _finite_pos(value):
    return isinstance(value, (int, float)) and math.isfinite(value) and value > 0


class LapDelta:
    MIN_SAMPLES = 10
    MIN_COVERAGE_RATIO = 0.60
    EDGE_MARGIN_M = 600.0
    TELEPORT_M = 1000.0
    IN_PITS_RESET_S = 1.5
    BOUNDARY_DEBOUNCE_S = 5.0

    def __init__(self, log=None):
        self.log = log
        self.context = None
        self.last_clock = None
        self.reference_version = 0
        self.reset_count = 0
        self.reset()

    def _emit(self, message):
        if callable(self.log):
            try:
                self.log(message)
            except Exception:
                pass

    def interrupt(self):
        self.previous = None
        self.samples = []
        self.collecting = False
        self.live_point = None
        self.delta = None
        self.in_pits_since = None
        self.was_in_pits_this_lap = False
        self.synthetic_lap_start = None
        self.status = 'Başlangıç çizgisi bekleniyor'

    def clear_reference(self):
        """Clear the active reference curve without interrupting live lap collection."""
        self.best_time = None
        self.reference_lap = None
        self.reference_start = None
        self.reference_length = None
        self.reference_source = None
        self.reference_sf_offset = 0.0
        self.reference = []
        self.distances = []
        self.reference_sectors = {}
        self.delta = None

    def reset(self):
        self.last_clock = None
        self.last_boundary_time = None
        self.best_time = None
        self.reference_lap = None
        self.reference_start = None
        self.reference_length = None
        self.reference_source = None
        self.reference_sf_offset = 0.0
        self.reference = []
        self.distances = []
        self.reference_sectors = {}
        self.sector_result = None
        self.reset_count += 1
        self.interrupt()

    def _sector_result(self, frame, previous, boundary, duration=None):
        if not previous:
            return
        number = None
        split = None
        if boundary:
            number = 3
            total = duration if _finite_pos(duration) else frame['lap_start']-previous['lap_start']
            second = previous.get('sector2')
            if _finite_pos(second) and total > second:
                split = total-second
        elif frame['lap'] == previous['lap']:
            if previous.get('sector') == 1 and frame.get('sector') == 2:
                number, split = 1, frame.get('sector1')
            elif previous.get('sector') == 2 and frame.get('sector') == 3:
                first, second = frame.get('sector1'), frame.get('sector2')
                if _finite_pos(first) and _finite_pos(second) and second > first:
                    number, split = 2, second-first
        if number and _finite_pos(split):
            reference = self.reference_sectors.get(number)
            self.sector_result = (number, split, None if reference is None else split-reference)

    def _detect_boundary(self, frame, previous, prev_elapsed, length):
        if previous is None:
            return False, None
        if (self.last_boundary_time is not None and
                abs(frame['time']-self.last_boundary_time) < self.BOUNDARY_DEBOUNCE_S):
            return False, None
        lap_inc = frame['lap'] == previous['lap']+1
        p_prev, p_curr = previous.get('physics_lap'), frame.get('physics_lap')
        s_prev, s_curr = previous.get('scoring_lap'), frame.get('scoring_lap')
        p_inc = (isinstance(p_prev, (int, float)) and isinstance(p_curr, (int, float)) and
                 p_curr == p_prev+1)
        s_inc = (isinstance(s_prev, (int, float)) and isinstance(s_curr, (int, float)) and
                 s_curr == s_prev+1)
        if lap_inc or p_inc or s_inc:
            kind = 'lap_inc' if lap_inc else ('physics_lap_inc' if p_inc else 'scoring_lap_inc')
            return True, kind
        if frame['lap_start'] > previous['lap_start']+10.0:
            return True, 'lap_start_jump'
        if (length is not None and length > 300.0 and
                not self.was_in_pits_this_lap and
                frame['lap'] >= 1 and
                frame.get('sf_offset_calibrated', True) and
                previous['distance'] > 0.85*length and frame['distance'] < 0.15*length and
                prev_elapsed is not None and prev_elapsed > 20.0):
            return True, 'distance_wrap'
        return False, None

    def _compute_duration(self, frame, previous, prev_elapsed):
        prev_start = self.synthetic_lap_start if self.synthetic_lap_start is not None else previous['lap_start']
        start_diff = frame['lap_start'] - prev_start
        if not math.isfinite(start_diff) or start_diff <= 5.0:
            start_diff = None
        last_lap = frame.get('last_lap_time')
        if not _finite_pos(last_lap) or last_lap <= 5.0:
            last_lap = None
        if last_lap is not None and start_diff is not None and abs(last_lap-start_diff) <= 2.0:
            return float(last_lap)
        if start_diff is not None:
            return float(start_diff)
        if last_lap is not None and prev_elapsed is not None and abs(last_lap-prev_elapsed) <= 2.0:
            return float(last_lap)
        if prev_elapsed is not None and math.isfinite(prev_elapsed) and prev_elapsed > 5.0:
            return float(prev_elapsed)
        if last_lap is not None:
            return float(last_lap)
        return None

    def _finish(self, frame, previous, duration, reason):
        length = frame.get('track_length')
        if not _finite_pos(length):
            length = previous.get('track_length')
        if not _finite_pos(length):
            self._emit(f'lap_rejected: lap={previous["lap"]} reason=invalid_track_length')
            return False
        length = float(length)
        if not self.collecting:
            self._emit(f'lap_rejected: lap={previous["lap"]} dur={duration} samples={len(self.samples)} reason=not_collecting boundary={reason}')
            return False
        if not _finite_pos(duration) or duration <= 5.0:
            self._emit(f'lap_rejected: lap={previous["lap"]} dur={duration} samples={len(self.samples)} reason=invalid_duration boundary={reason}')
            return False
        duration = float(duration)

        # Build strictly increasing distance curve anchored at (0.0, 0.0) and (length, duration).
        measured = []
        clean = [(0.0, 0.0)]
        for d, t in self.samples:
            if not (math.isfinite(d) and math.isfinite(t)):
                continue
            if d <= 0.0 or d >= length or t < 0.0 or t >= duration:
                continue
            if d > clean[-1][0] and t >= clean[-1][1]:
                pt = (float(d), float(t))
                clean.append(pt)
                measured.append(pt)
        clean.append((length, duration))

        sample_count = len(clean)
        d_first = measured[0][0] if measured else None
        d_last = measured[-1][0] if measured else None
        span = (d_last - d_first) if (d_first is not None and d_last is not None) else 0.0
        min_span = self.MIN_COVERAGE_RATIO * length
        start_ok = d_first is not None and d_first < self.EDGE_MARGIN_M
        end_ok = d_last is not None and d_last > (length - self.EDGE_MARGIN_M)
        span_ok = span >= min_span or (length <= self.EDGE_MARGIN_M*2 and d_last is not None and d_last >= min_span)

        if sample_count < self.MIN_SAMPLES or not start_ok or not end_ok or not span_ok:
            self._emit(
                f'lap_rejected: lap={previous["lap"]} dur={duration:.3f}s samples={sample_count} '
                f'span={d_first}..{d_last}/{length:.1f} boundary={reason} '
                f'checks=cnt:{sample_count >= self.MIN_SAMPLES},start:{start_ok},end:{end_ok},cov:{span_ok}'
            )
            return False

        if self.best_time is not None and duration >= self.best_time:
            self._emit(
                f'lap_slower: lap={previous["lap"]} dur={duration:.3f}s best={self.best_time:.3f}s '
                f'samples={sample_count} boundary={reason}'
            )
            return False

        prev_best = self.best_time
        self.best_time = duration
        self.reference = clean
        self.distances = [d for d, _ in clean]
        self.reference_sectors = sector_times(previous.get('sector1'), previous.get('sector2'), duration)
        self.reference_lap = previous['lap']
        self.reference_start = previous['lap_start']
        self.reference_length = length
        self.reference_source = 'session-best'
        self.reference_sf_offset = float(frame.get('sf_offset', 0.0) or 0.0)
        self.reference_version += 1
        self._emit(
            f'lap_saved: lap={previous["lap"]} dur={duration:.3f}s prev_best={prev_best} '
            f'samples={sample_count} span={d_first:.1f}..{d_last:.1f}/{length:.1f} '
            f'ver={self.reference_version} boundary={reason}'
        )
        return True

    def _is_restarted(self, frame, previous):
        if previous is None:
            return False
        if frame['time'] < previous['time'] - 5.0:
            return True
        if frame['lap'] < previous['lap'] and frame['lap_start'] < previous['lap_start'] - 1.0:
            p_prev, p_curr = previous.get('physics_lap'), frame.get('physics_lap')
            s_prev, s_curr = previous.get('scoring_lap'), frame.get('scoring_lap')
            if p_prev is not None and p_curr is not None and s_prev is not None and s_curr is not None:
                return p_curr < p_prev and s_curr < s_prev
            return True
        return False

    def update(self, frame):
        if frame is None:
            # A single failed snapshot must not erase a whole reference lap.
            self.delta = None
            self.status = 'Telemetri bekleniyor'
            return None
        if not all(isinstance(frame.get(k), (int, float)) and math.isfinite(frame[k])
                   for k in ('time', 'lap_start', 'lap', 'distance')):
            self.interrupt()
            return None

        context = tuple(frame[k] for k in ('track', 'vehicle', 'session'))
        previous = self.previous

        # Out-of-order / small backward jitter on the same lap must NOT abort collection.
        same_lap = (context == self.context and previous is not None and
                    frame['lap'] == previous['lap'] and
                    abs(frame['lap_start']-previous['lap_start']) <= 1.0)
        if (context == self.context and previous is not None and
                self.last_clock is not None and 0 < self.last_clock-frame['time'] <= (2.0 if same_lap else 0.5)):
            return self.delta

        if context != self.context or self._is_restarted(frame, previous):
            reason = 'context_change' if context != self.context else 'session_restart'
            if self.context is not None:
                self._emit(f'collecting_reset: reason={reason} context={context}')
            self.reset()
            self.context = context
            previous = None
        elif self.last_clock is not None and frame['time'] < self.last_clock:
            # Larger backwards clock correction without full session restart:
            # keep reference lap intact and avoid aborting unless > 5s (handled above).
            return self.delta

        self.last_clock = frame['time']
        length = frame.get('track_length')
        length = float(length) if _finite_pos(length) else None

        # Clear synthetic lap start once real lap_start catches up.
        if self.synthetic_lap_start is not None and frame['lap_start'] >= self.synthetic_lap_start - 2.0:
            self.synthetic_lap_start = None

        prev_elapsed = None
        if previous is not None:
            prev_start = self.synthetic_lap_start if self.synthetic_lap_start is not None else previous['lap_start']
            prev_elapsed = max(0.0, previous['time'] - prev_start)

        boundary, boundary_reason = self._detect_boundary(frame, previous, prev_elapsed, length)
        if boundary:
            duration = self._compute_duration(frame, previous, prev_elapsed)
            self._sector_result(frame, previous, True, duration=duration)
            if not frame.get('sf_offset_just_calibrated'):
                self._finish(frame, previous, duration, boundary_reason)
            self.last_boundary_time = frame['time']
            self.samples = [(0.0, 0.0)]
            self.collecting = True
            self.live_point = None
            self.in_pits_since = None
            self.was_in_pits_this_lap = False
            if boundary_reason == 'distance_wrap' and frame['lap_start'] <= previous['lap_start'] + 10.0:
                self.synthetic_lap_start = frame['time']
            else:
                self.synthetic_lap_start = None
            self._emit(
                f'collecting_start: lap={frame["lap"]} start={frame["lap_start"]:.3f} '
                f'dist={frame["distance"]:.1f} reason={boundary_reason}'
            )
        else:
            self._sector_result(frame, previous, False)

        effective_start = self.synthetic_lap_start if self.synthetic_lap_start is not None else frame['lap_start']
        raw_elapsed = frame['time'] - effective_start
        if -1.0 <= raw_elapsed < 0.0:
            elapsed = 0.0
        else:
            elapsed = raw_elapsed

        distance = float(frame['distance'])
        # Right at a lap boundary, stale old-lap distance (> length - 250) can lag by 1-2 ticks.
        if (length is not None and length > 300.0 and distance > length - 250.0 and
                (boundary or (self.collecting and len(self.samples) == 1 and 0.0 <= elapsed <= 1.5))):
            distance = 0.0

        # If HUD attaches right at the start/standing start, begin collecting automatically.
        if (not self.collecting and not self.was_in_pits_this_lap and
                not frame.get('in_pits') and 0.0 <= elapsed <= 3.0 and
                0.0 <= distance <= 350.0):
            self.collecting = True
            self.samples = [(0.0, 0.0)]
            self._emit(
                f'collecting_start: lap={frame["lap"]} start={effective_start:.3f} '
                f'dist={distance:.1f} reason=line_attach'
            )

        self.previous = dict(frame)
        self.delta = None

        # Only reset collection if in_pits stays true for >= 1.5s.
        if frame.get('in_pits'):
            if self.in_pits_since is None:
                self.in_pits_since = frame['time']
            elif frame['time'] - self.in_pits_since >= self.IN_PITS_RESET_S:
                if self.collecting:
                    self._emit(f'collecting_reset: reason=in_pits_1.5s lap={frame["lap"]} dist={distance:.1f}')
                self.collecting = False
                self.samples = []
                self.live_point = None
                self.was_in_pits_this_lap = True
            self.status = 'Pit çıkışı / başlangıç çizgisi bekleniyor'
            return None
        else:
            self.in_pits_since = None

        if elapsed < 0.0 or distance < -50.0:
            self.status = 'Başlangıç çizgisi bekleniyor'
            return None

        # Near-line interpolation can briefly be a few metres negative.
        distance = max(0.0, distance)

        if self.collecting:
            if not self.samples:
                if distance < self.EDGE_MARGIN_M:
                    self.samples = [(0.0, 0.0)]
            if self.samples:
                last_distance, last_elapsed = self.samples[-1]
                premature_wrap = (length is not None and length > 300.0 and
                                  last_distance > length - 300.0 and distance < 300.0)
                if distance - last_distance > self.TELEPORT_M:
                    self._emit(
                        f'collecting_reset: reason=teleport lap={frame["lap"]} '
                        f'from={last_distance:.1f} to={distance:.1f}'
                    )
                    self.collecting = False
                    self.samples = []
                elif (not premature_wrap and distance > last_distance and
                      elapsed >= last_elapsed and (length is None or distance < length)):
                    self.samples.append((distance, elapsed))

        if not self.reference:
            self.status = 'İlk tam tur kaydediliyor' if self.collecting else 'Başlangıç çizgisi bekleniyor'
            return None

        # Live delta evaluation against active reference curve.
        key = (frame['lap'], effective_start)
        if self.live_point is not None and self.live_point[0] == key:
            _, old_distance, old_elapsed = self.live_point
            if distance == old_distance:
                distance, elapsed = old_distance, old_elapsed
        self.live_point = (key, distance, elapsed)

        index = bisect_left(self.distances, distance)
        if index == len(self.reference):
            self.status = 'Tur sonu bekleniyor'
            return None
        if index == 0:
            reference_elapsed = self.reference[0][1]
        else:
            a, b = self.reference[index-1], self.reference[index]
            span = b[0]-a[0]
            fraction = (distance-a[0])/span if span > 0 else 0.0
            reference_elapsed = a[1]+fraction*(b[1]-a[1])

        self.delta = elapsed-reference_elapsed
        self.status = ('Tüm zamanların en iyi turuna göre' if self.reference_source == 'all-time-pb'
                       else 'Seansın en iyi turuna göre')
        return self.delta
