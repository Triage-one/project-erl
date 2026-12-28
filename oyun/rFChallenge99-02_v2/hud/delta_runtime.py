"""Latest-only telemetry feed, short display smoothing, and bounded diagnostic trace."""
import ctypes as c
from datetime import datetime
import math
from pathlib import Path
import sys
import threading
import time

try:
    from game_config import atomic_write_text, fallback_path
except Exception:
    atomic_write_text = None
    fallback_path = None

DEBUG_LOG = Path(__file__).parent/'runtime'/'delta-debug.log'
OVERLAY_ERROR_LOG = Path(__file__).parent/'runtime'/'hud-errors.log'


class DeltaDebugLog:
    """Thread-safe state-transition diagnostic log capped at max_lines per run."""
    def __init__(self, path=DEBUG_LOG, max_lines=200, use_fallback=None):
        self.path = Path(path)
        self.max_lines = max_lines
        self.use_fallback = (self.path in (DEBUG_LOG, OVERLAY_ERROR_LOG)) if use_fallback is None else bool(use_fallback)
        self._lock = threading.Lock()
        self._count = 0
        self._initialized = False
        self._active_path = None

    def reset(self, path=None):
        with self._lock:
            if path is not None:
                self.path = Path(path)
            self._count = 0
            self._initialized = False
            self._active_path = None

    def _candidate_paths(self):
        if self._active_path is not None:
            return (self._active_path,)
        if self.use_fallback and callable(fallback_path):
            alt = fallback_path(self.path)
            if alt != self.path:
                return (self.path, alt)
        return (self.path,)

    def log(self, message):
        with self._lock:
            if self._count >= self.max_lines:
                return
            stamp = datetime.now().strftime('%Y-%m-%d %H:%M:%S.%f')[:-3]
            line = f'[{stamp}] {message}\n'
            mode = 'a' if self._initialized else 'w'
            for candidate in self._candidate_paths():
                try:
                    if not self._initialized and callable(atomic_write_text):
                        atomic_write_text(candidate, line)
                    else:
                        candidate.parent.mkdir(parents=True, exist_ok=True)
                        with candidate.open(mode, encoding='utf-8') as handle:
                            handle.write(line)
                    self._active_path = candidate
                    self._initialized = True
                    self._count += 1
                    return
                except OSError:
                    continue


debug_log = DeltaDebugLog()
overlay_error_log = DeltaDebugLog(path=OVERLAY_ERROR_LOG, max_lines=200, use_fallback=True)
_overlay_error_state = {}
_overlay_error_lock = threading.Lock()


def log_overlay_error(panel, exc):
    """Log bounded overlay tick exceptions without spamming repeating errors."""
    summary = f'{type(exc).__name__}: {exc}'
    now = time.monotonic()
    with _overlay_error_lock:
        previous = _overlay_error_state.get(panel)
        if previous is not None and previous[0] == summary and now - previous[1] < 5.0:
            return
        _overlay_error_state[panel] = (summary, now)
    overlay_error_log.log(f'{panel}: {summary}')


class AcquisitionTimer:
    """Per-thread high resolution wait; never changes global timer settings."""
    def __init__(self):
        self.handle = None
        if sys.platform == 'win32':
            from ctypes import wintypes as w
            self.kernel = c.WinDLL('kernel32', use_last_error=True)
            self.kernel.CreateWaitableTimerExW.argtypes = [c.c_void_p, w.LPCWSTR, w.DWORD, w.DWORD]
            self.kernel.CreateWaitableTimerExW.restype = w.HANDLE
            self.kernel.SetWaitableTimer.argtypes = [w.HANDLE, c.POINTER(c.c_int64), w.LONG, c.c_void_p, c.c_void_p, w.BOOL]
            self.kernel.WaitForSingleObject.argtypes = [w.HANDLE, w.DWORD]
            self.kernel.CloseHandle.argtypes = [w.HANDLE]
            self.handle = self.kernel.CreateWaitableTimerExW(None, None, 2, 0x1F0003)

    def wait(self, stop, seconds):
        if seconds <= 0:
            return
        if self.handle and seconds < .05:
            due = c.c_int64(-max(1, round(seconds*10_000_000)))
            if self.kernel.SetWaitableTimer(self.handle, c.byref(due), 0, None, None, False):
                self.kernel.WaitForSingleObject(self.handle, 50)
                return
        stop.wait(seconds)

    def close(self):
        if self.handle:
            self.kernel.CloseHandle(self.handle)
            self.handle = None


class TelemetryFeed:
    def __init__(self, reader, on_sample=None, active_period=1/120, background_period=.05, on_error=None):
        self.reader = reader
        self.active_period = active_period
        self.background_period = background_period
        self.on_sample = on_sample
        self.on_error = on_error
        self.stop = threading.Event()
        self.background = threading.Event()
        self.activity = threading.Condition()
        self.lock = threading.Lock()
        self.latest = (0, None, False, 'rFactor bekleniyor', time.monotonic())
        self.thread = threading.Thread(target=self.run, name='Delta telemetry', daemon=True)
        self.thread.start()

    def run(self):
        sequence = 0
        timer = AcquisitionTimer()
        try:
            while not self.stop.is_set():
                # Hidden HUDs sleep until the UI reports the game foreground
                # again. No telemetry polling or sample processing while idle.
                with self.activity:
                    while self.background.is_set() and not self.stop.is_set():
                        self.activity.wait()
                if self.stop.is_set():
                    break
                started = time.monotonic()
                try:
                    frame = self.reader.read()
                    if self.stop.is_set():
                        break
                    if self.on_sample is not None and not self.background.is_set():
                        self.on_sample(frame)
                    sequence += 1
                    with self.lock:
                        self.latest = (sequence, frame, self.reader.in_car, self.reader.status, time.monotonic())
                except Exception as exc:
                    if self.on_error is not None:
                        try:
                            self.on_error(exc)
                        except Exception:
                            pass
                    sequence += 1
                    with self.lock:
                        self.latest = (sequence, None, False, 'Telemetri okuma hatası', time.monotonic())
                    timer.wait(self.stop, .25)
                    continue
                # No queue/backlog and no Tk work on this thread. In-game menu
                # polling is deliberately cheaper than active driving.
                period = (max(self.background_period, self.active_period) if self.background.is_set() else self.active_period) if self.reader.in_car else max(.1, self.active_period)
                timer.wait(self.stop, max(0, period-(time.monotonic()-started)))
        finally:
            timer.close()
            close_reader = getattr(self.reader, 'close', None)
            if callable(close_reader):
                try:
                    close_reader()
                except Exception:
                    pass

    def sample(self):
        with self.lock:
            return self.latest

    def set_background(self, background):
        with self.activity:
            if self.background.is_set() == background:
                return
            if background:
                self.background.set()
            else:
                self.background.clear()
                self.activity.notify_all()

    def close(self):
        self.stop.set()
        with self.activity:
            self.activity.notify_all()
        self.thread.join(timeout=1)


class DeltaSmoother:
    """Smooth only presentation; measured laps and sector times stay raw.

    A 55 ms time constant damps scoring corrections. Large real changes use
    25 ms to stay responsive; short missing snapshots hold for at most 100 ms.
    """
    def __init__(self):
        self.reset()

    def reset(self):
        self.value = None
        self.key = None
        self.updated = None
        self.last_good = None

    def update(self, target, now, key):
        if key != self.key:
            self.reset()
            self.key = key
        if target is None or not math.isfinite(target):
            self.updated = now
            if self.last_good is not None and now-self.last_good <= .25:
                return self.value
            self.value = None
            return None
        if self.value is None or self.updated is None or now-self.updated > .25:
            self.value = target
        else:
            dt = max(0, now-self.updated)
            tau = .025 if abs(target-self.value) > .15 else .055
            self.value += -math.expm1(-dt/tau)*(target-self.value)
        self.last_good = self.updated = now
        return self.value
