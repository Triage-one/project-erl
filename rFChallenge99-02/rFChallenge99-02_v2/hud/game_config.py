"""Per-install rFactor location; works with any rFactor 1 version or mod.

The running rFactor.exe wins over the saved folder, so multiple installs
(different mods or versions) work automatically without manual switching.
"""
import json
import os
from pathlib import Path
import tempfile
import threading
import time

ROOT = Path(__file__).resolve().parent
FALLBACK_ROOT = Path(os.environ.get('LOCALAPPDATA') or Path.home())/'Rf1Launcher'/'hud'
CONFIG = ROOT/'profiles'/'game.json'
CACHE_SECONDS = 2
_cache_lock = threading.Lock()
_cache = [-float('inf'), None]  # (monotonic time, resolved default game directory)


def fallback_path(path):
    """Map an app-local state path into %LOCALAPPDATA%\\Rf1Launcher\\hud\\."""
    path = Path(path)
    try:
        relative = path.resolve().relative_to(ROOT)
    except ValueError:
        relative = Path(path.name)
    return FALLBACK_ROOT/relative


def state_read_paths(path):
    """Return candidate paths to read state from, preferring newer LocalAppData writes."""
    primary = Path(path)
    alt = fallback_path(primary)
    if alt == primary:
        return (primary,)
    try:
        alt_exists = alt.exists()
        primary_exists = primary.exists()
        if alt_exists and (not primary_exists or alt.stat().st_mtime >= primary.stat().st_mtime):
            return (alt, primary)
    except OSError:
        pass
    return (primary, alt)


def atomic_write_text(path, content, encoding='utf-8'):
    """Write text atomically using a unique sibling temp file and os.replace."""
    target = Path(path)
    target.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = None
    try:
        with tempfile.NamedTemporaryFile(
            mode='w',
            encoding=encoding,
            dir=target.parent,
            prefix=f'.{target.name}.',
            suffix='.tmp',
            delete=False,
        ) as handle:
            tmp_path = Path(handle.name)
            handle.write(content)
            handle.flush()
        os.replace(tmp_path, target)
        tmp_path = None
        return target
    finally:
        if tmp_path is not None:
            try:
                tmp_path.unlink(missing_ok=True)
            except OSError:
                pass


def write_state_text(path, content, suffix='.tmp'):
    """Write text atomically to path, falling back to LocalAppData if read-only."""
    primary = Path(path)
    alt = fallback_path(primary)
    targets = (primary,) if alt == primary else (primary, alt)
    last_error = None
    for target in targets:
        try:
            return atomic_write_text(target, content)
        except OSError as exc:
            last_error = exc
    if last_error is not None:
        raise last_error
    raise OSError('State path could not be written')


def valid_game(path):
    try:
        path = Path(path)
        return (path/'rFactor.exe').is_file() and (path/'GameData').is_dir()
    except OSError:
        return False


def running_games():
    """Folders of every running rFactor.exe (the dedicated server is a different exe)."""
    if os.name != 'nt':
        return []
    import ctypes as c
    from ctypes import wintypes as w

    class ProcessEntry(c.Structure):
        _fields_ = [('dwSize', w.DWORD), ('cntUsage', w.DWORD), ('th32ProcessID', w.DWORD),
                    ('th32DefaultHeapID', c.c_size_t), ('th32ModuleID', w.DWORD),
                    ('cntThreads', w.DWORD), ('th32ParentProcessID', w.DWORD),
                    ('pcPriClassBase', w.LONG), ('dwFlags', w.DWORD), ('szExeFile', w.WCHAR*260)]

    k = c.WinDLL('kernel32', use_last_error=True)
    k.CreateToolhelp32Snapshot.argtypes = [w.DWORD, w.DWORD]
    k.CreateToolhelp32Snapshot.restype = w.HANDLE
    k.Process32FirstW.argtypes = [w.HANDLE, c.POINTER(ProcessEntry)]
    k.Process32NextW.argtypes = [w.HANDLE, c.POINTER(ProcessEntry)]
    k.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
    k.OpenProcess.restype = w.HANDLE
    k.QueryFullProcessImageNameW.argtypes = [w.HANDLE, w.DWORD, w.LPWSTR, c.POINTER(w.DWORD)]
    k.CloseHandle.argtypes = [w.HANDLE]
    snapshot = k.CreateToolhelp32Snapshot(2, 0)
    if not snapshot or snapshot == c.c_void_p(-1).value:
        return []
    pids = []
    try:
        entry = ProcessEntry()
        entry.dwSize = c.sizeof(entry)
        available = k.Process32FirstW(snapshot, c.byref(entry))
        while available:
            if entry.szExeFile.casefold() == 'rfactor.exe':
                pids.append(entry.th32ProcessID)
            available = k.Process32NextW(snapshot, c.byref(entry))
    finally:
        k.CloseHandle(snapshot)
    folders = []
    for pid in pids:
        handle = k.OpenProcess(0x1000, False, pid)  # PROCESS_QUERY_LIMITED_INFORMATION
        if not handle:
            continue
        try:
            path, length = c.create_unicode_buffer(32768), w.DWORD(32768)
            if k.QueryFullProcessImageNameW(handle, 0, path, c.byref(length)):
                folders.append(Path(path.value).resolve().parent)
        finally:
            k.CloseHandle(handle)
    return folders


def running_game():
    """The single running install, or None when none or several different ones run."""
    found = {folder for folder in running_games() if valid_game(folder)}
    return found.pop() if len(found) == 1 else None


def saved_game_directory(config=CONFIG):
    candidates = []
    if os.environ.get('RFACTOR_GAME'):
        candidates.append(Path(os.environ['RFACTOR_GAME']))
    paths = state_read_paths(config) if config == CONFIG else (Path(config),)
    for candidate_cfg in paths:
        try:
            data = json.loads(candidate_cfg.read_text(encoding='utf-8'))
            if isinstance(data, dict) and data.get('game'):
                candidates.append(Path(data['game']))
        except (OSError, ValueError, KeyError, TypeError):
            pass
    candidates += [ROOT/'rFactor', ROOT.parent/'rFactor']
    return next((path for path in candidates if valid_game(path)), ROOT/'rFactor')


def game_directory(config=CONFIG):
    """Running rFactor's folder, else the saved one. Cheap enough to call per sample."""
    if config != CONFIG:
        return saved_game_directory(config)
    now = time.monotonic()
    with _cache_lock:
        if now-_cache[0] < CACHE_SECONDS and _cache[1] is not None:
            return _cache[1]
    resolved = running_game() or saved_game_directory(config)
    with _cache_lock:
        _cache[1] = resolved
        _cache[0] = now
    return resolved


def save_game_directory(path, config=CONFIG):
    path = Path(path).resolve()
    if not valid_game(path):
        raise ValueError('rFactor.exe ve GameData içeren oyun klasörünü seç.')
    payload = json.dumps({'game': str(path)}, ensure_ascii=False, indent=2)
    if config == CONFIG:
        write_state_text(config, payload)
    else:
        atomic_write_text(config, payload)
    with _cache_lock:
        _cache[0] = -float('inf')
    return path
