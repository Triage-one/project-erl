"""Remember HUD locations, seeded from the user's 1920x1080 mirror layout."""
import ctypes as c
from ctypes import wintypes as w
import json
import math
from pathlib import Path, PureWindowsPath
import sys
import threading

from game_config import atomic_write_text, state_read_paths, write_state_text

LAYOUT_PATH = Path(__file__).parent/'profiles'/'hud_layout.json'
_LAYOUT_LOCK = threading.RLock()
DEFAULTS = {
    'pit_menu': dict(screen=[1920, 1080], position=[12, 885], width=350, bottom=1063),
    'driving': dict(screen=[1920, 1080], position=[1120, 913], width=200, bottom=1063),
    'vehicle_status': dict(screen=[1920, 1080], position=[1538, 869], width=356, bottom=1063),
    'track_map': dict(screen=[1920, 1080], position=[1620, 310], width=280),
    'standings': dict(screen=[1920, 1080], position=[1480, 24], width=420),
    'delta': dict(screen=[1920, 1080], position=[626, 119], width=672),
    'pedal': dict(screen=[1920, 1080], position=[770, 963], width=260, bottom=1063),
    'delivery': dict(screen=[1920, 1080], position=[800, 40], width=320),
}

_MONITOR_DEFAULTTONEAREST = 2
_SM_XVIRTUALSCREEN = 76
_SM_YVIRTUALSCREEN = 77
_SM_CXVIRTUALSCREEN = 78
_SM_CYVIRTUALSCREEN = 79


class _MonitorInfo(c.Structure):
    _fields_ = [
        ('cbSize', w.DWORD),
        ('rcMonitor', w.RECT),
        ('rcWork', w.RECT),
        ('dwFlags', w.DWORD),
    ]


def _win_apis():
    user = c.WinDLL('user32', use_last_error=True)
    kernel = c.WinDLL('kernel32', use_last_error=True)
    user.GetSystemMetrics.argtypes = [c.c_int]
    user.GetSystemMetrics.restype = c.c_int
    user.GetForegroundWindow.restype = w.HWND
    user.IsIconic.argtypes = [w.HWND]
    user.IsIconic.restype = w.BOOL
    user.IsWindowVisible.argtypes = [w.HWND]
    user.IsWindowVisible.restype = w.BOOL
    user.GetWindowThreadProcessId.argtypes = [w.HWND, c.POINTER(w.DWORD)]
    user.GetWindowThreadProcessId.restype = w.DWORD
    user.GetWindowRect.argtypes = [w.HWND, c.POINTER(w.RECT)]
    user.GetWindowRect.restype = w.BOOL
    user.MonitorFromWindow.argtypes = [w.HWND, w.DWORD]
    user.MonitorFromWindow.restype = w.HANDLE
    user.GetMonitorInfoW.argtypes = [w.HANDLE, c.POINTER(_MonitorInfo)]
    user.GetMonitorInfoW.restype = w.BOOL
    kernel.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
    kernel.OpenProcess.restype = w.HANDLE
    kernel.QueryFullProcessImageNameW.argtypes = [w.HANDLE, w.DWORD, w.LPWSTR, c.POINTER(w.DWORD)]
    kernel.QueryFullProcessImageNameW.restype = w.BOOL
    kernel.CloseHandle.argtypes = [w.HANDLE]
    kernel.CloseHandle.restype = w.BOOL
    return user, kernel


def _is_rfactor_hwnd(hwnd, user, kernel):
    if not hwnd or user.IsIconic(hwnd):
        return False
    pid = w.DWORD()
    user.GetWindowThreadProcessId(hwnd, c.byref(pid))
    if not pid.value:
        return False
    handle = kernel.OpenProcess(0x1000, False, pid.value)
    if not handle:
        return False
    try:
        buf = c.create_unicode_buffer(32768)
        size = w.DWORD(32768)
        if kernel.QueryFullProcessImageNameW(handle, 0, buf, c.byref(size)):
            return PureWindowsPath(buf.value).name.lower() == 'rfactor.exe'
    finally:
        kernel.CloseHandle(handle)
    return False


def _find_rfactor_hwnd(user, kernel):
    fg = user.GetForegroundWindow()
    if _is_rfactor_hwnd(fg, user, kernel):
        return fg
    found = [None]
    enum_proc = c.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)

    def callback(hwnd, _lparam):
        if user.IsWindowVisible(hwnd) and _is_rfactor_hwnd(hwnd, user, kernel):
            rect = w.RECT()
            if user.GetWindowRect(hwnd, c.byref(rect)) and (rect.right - rect.left) >= 320 and (rect.bottom - rect.top) >= 200:
                found[0] = hwnd
                return False
        return True

    user.EnumWindows.argtypes = [enum_proc, w.LPARAM]
    user.EnumWindows.restype = w.BOOL
    try:
        user.EnumWindows(enum_proc(callback), 0)
    except OSError:
        return None
    return found[0]


def virtual_screen_rect(fallback_width, fallback_height):
    """Return (x, y, width, height) of the Windows virtual desktop."""
    if sys.platform == 'win32':
        try:
            user, _ = _win_apis()
            vx = user.GetSystemMetrics(_SM_XVIRTUALSCREEN)
            vy = user.GetSystemMetrics(_SM_YVIRTUALSCREEN)
            vw = user.GetSystemMetrics(_SM_CXVIRTUALSCREEN)
            vh = user.GetSystemMetrics(_SM_CYVIRTUALSCREEN)
            if vw > 0 and vh > 0:
                return (vx, vy, vw, vh)
        except OSError:
            pass
    return (0, 0, fallback_width, fallback_height)


def active_monitor_rect(fallback_width, fallback_height):
    """Return (x, y, width, height) of rFactor.exe's monitor, or primary monitor fallback."""
    if sys.platform == 'win32':
        try:
            user, kernel = _win_apis()
            hwnd = _find_rfactor_hwnd(user, kernel)
            if hwnd:
                hmon = user.MonitorFromWindow(hwnd, _MONITOR_DEFAULTTONEAREST)
                if hmon:
                    info = _MonitorInfo()
                    info.cbSize = c.sizeof(info)
                    if user.GetMonitorInfoW(hmon, c.byref(info)):
                        rc = info.rcMonitor
                        mw, mh = rc.right - rc.left, rc.bottom - rc.top
                        if mw > 0 and mh > 0:
                            return (rc.left, rc.top, mw, mh)
        except OSError:
            pass
    return (0, 0, fallback_width, fallback_height)


def load_layout(path=LAYOUT_PATH):
    with _LAYOUT_LOCK:
        candidates = state_read_paths(path) if path == LAYOUT_PATH else (Path(path),)
        for candidate in candidates:
            try:
                data = json.loads(candidate.read_text(encoding='utf-8'))
                if isinstance(data, dict):
                    return data
            except (OSError, ValueError):
                continue
        return {}


def has_saved_position(name, path=LAYOUT_PATH):
    return name in load_layout(path)


def is_layout_locked(path=LAYOUT_PATH):
    return bool(load_layout(path).get('_locked', False))


def save_layout_locked(locked, path=LAYOUT_PATH):
    with _LAYOUT_LOCK:
        data = load_layout(path)
        data['_locked'] = bool(locked)
        payload = json.dumps(data, ensure_ascii=False, indent=2)+'\n'
        if path == LAYOUT_PATH:
            try:
                write_state_text(path, payload)
                return True
            except OSError:
                return False
        try:
            atomic_write_text(path, payload)
            return True
        except OSError:
            return False


def panel_position(name, screen_width, screen_height, width, height, path=LAYOUT_PATH,
                   monitor_rect=None, virtual_rect=None):
    layout_data = load_layout(path)
    from_saved = name in layout_data
    saved = layout_data.get(name, DEFAULTS[name])
    try:
        sw, sh = saved['screen']
        x, y = saved['position']
        old_width = saved['width']
        if not all(isinstance(v, (int, float)) and math.isfinite(v) for v in (sw, sh, x, y, old_width)) or min(sw, sh, old_width) <= 0:
            raise ValueError('Invalid HUD position')
    except (KeyError, TypeError, ValueError):
        from_saved = False
        saved = DEFAULTS[name]
        sw, sh = saved['screen']
        x, y = saved['position']
        old_width = saved['width']

    if from_saved:
        # Preserve dragged coordinates across multi-monitor virtual desktop bounds.
        vx, vy, vw, vh = virtual_rect if virtual_rect is not None else virtual_screen_rect(screen_width, screen_height)
        x = round((x+old_width/2)*screen_width/sw-width/2)
        y = round(y*screen_height/sh)
        bottom = saved.get('bottom')
        if isinstance(bottom, (int, float)) and math.isfinite(bottom):
            y = round(bottom*screen_height/sh)-height
        x = max(vx, min(x, vx+max(0, vw-width)))
        y = max(vy, min(y, vy+max(0, vh-height)))
    else:
        # Anchor default positions to rFactor.exe's active monitor rect.
        mx, my, mw, mh = monitor_rect if monitor_rect is not None else active_monitor_rect(screen_width, screen_height)
        x = mx+round((x+old_width/2)*mw/sw-width/2)
        y = my+round(y*mh/sh)
        bottom = saved.get('bottom')
        if isinstance(bottom, (int, float)) and math.isfinite(bottom):
            y = my+round(bottom*mh/sh)-height
        x = max(mx, min(x, mx+max(0, mw-width)))
        y = max(my, min(y, my+max(0, mh-height)))
    return f'{x:+d}{y:+d}'


def save_panel_position(name, x, y, screen_width, screen_height, width, path=LAYOUT_PATH):
    with _LAYOUT_LOCK:
        data = load_layout(path)
        data[name] = dict(screen=[screen_width, screen_height], position=[x, y], width=width)
        payload = json.dumps(data, ensure_ascii=False, indent=2)+'\n'
        if path == LAYOUT_PATH:
            try:
                write_state_text(path, payload)
                return True
            except OSError:
                return False
        try:
            atomic_write_text(path, payload)
            return True
        except OSError:
            return False
