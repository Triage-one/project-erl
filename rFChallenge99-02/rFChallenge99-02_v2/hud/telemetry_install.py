"""Explicit offline installation of the two read-only rFactor telemetry plugins."""
import ctypes as c
from ctypes import wintypes as w
from datetime import datetime
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import tempfile

from game_config import ROOT, fallback_path, valid_game

NAMES = ('rFactorSharedMemoryMap.dll', 'RCCPitRecorder.dll')
BRIDGE = 'RCCNetworkBridgeExperimental.dll'


def game_running():
    if os.name != 'nt':
        return False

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
    k.CloseHandle.argtypes = [w.HANDLE]
    snapshot = k.CreateToolhelp32Snapshot(2, 0)
    if not snapshot or snapshot == c.c_void_p(-1).value:
        return False
    try:
        entry = ProcessEntry()
        entry.dwSize = c.sizeof(entry)
        available = k.Process32FirstW(snapshot, c.byref(entry))
        while available:
            if entry.szExeFile.casefold() in ('rfactor.exe', 'rfactor dedicated.exe'):
                return True
            available = k.Process32NextW(snapshot, c.byref(entry))
        return False
    finally:
        k.CloseHandle(snapshot)


def plugin_assets(root=ROOT):
    manifest = root/'plugins'/'manifest.json'
    if manifest.exists():
        expected = json.loads(manifest.read_text(encoding='utf-8'))
        # The manifest decides the plugin set: telemetry ships the recorder, overlays the send-only bridge.
        assets = [(name, root/'plugins'/name, digest) for name, digest in expected.items()]
    else:
        pit = root/'native/pit_recorder/build/RCCPitRecorder.dll'
        verified = json.loads(pit.with_name('verified.json').read_text(encoding='utf-8'))
        shared = root/'downloads/rfactor-telemetry-2.0.0.0/rFactorSharedMemoryMap.dll'
        assets = [(NAMES[0], shared, hashlib.sha256(shared.read_bytes()).hexdigest()),
                  (NAMES[1], pit, verified['dll_sha256'])]
    for name, path, digest in assets:
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError(name+': paket doğrulaması başarısız.')
        if len(data) < 64 or data[:2] != b'MZ':
            raise ValueError(name+': geçersiz DLL.')
        offset = struct.unpack_from('<I', data, 60)[0]
        if (offset+24 > len(data) or data[offset:offset+4] != b'PE\0\0' or
                struct.unpack_from('<H', data, offset+4)[0] != 0x14c or
                not struct.unpack_from('<H', data, offset+22)[0] & 0x2000):
            raise ValueError(name+': rFactor 1 için x86 DLL gerekli.')
    return assets


def install_plugins(game, root=ROOT):
    game = Path(game).resolve()
    if not valid_game(game):
        raise ValueError('Geçerli rFactor oyun klasörünü seç.')
    if game_running():
        raise RuntimeError('Eklenti kurulumu için rFactor ve sunucusunu kapat.')
    assets = plugin_assets(root)
    plugins = game/'Plugins'
    conflicts = [p.name for p in plugins.glob('*.dll')
                 if 'sharedmemory' in p.name.lower() and p.name.lower() != NAMES[0].lower()]
    if conflicts:
        raise RuntimeError('Farklı bellek eklentisi bulundu: '+', '.join(conflicts))
    # The bridge already embeds the recorder; preserve it instead of recording twice.
    if (plugins/BRIDGE).exists():
        assets = [asset for asset in assets if asset[0] != NAMES[1]]
    backup_name = 'plugins-'+datetime.now().strftime('%Y%m%d-%H%M%S-%f')
    backup = root/'backups'/backup_name
    backup_fallback = fallback_path(ROOT/'backups'/backup_name)
    active_backup = None

    def backup_file(target):
        nonlocal active_backup
        candidates = (active_backup,) if active_backup is not None else (
            (backup,) if backup_fallback == backup else (backup, backup_fallback)
        )
        last_exc = None
        for candidate in candidates:
            try:
                candidate.mkdir(parents=True, exist_ok=True)
                shutil.copy2(target, candidate/target.name)
                active_backup = candidate
                return
            except OSError as exc:
                last_exc = exc
        if last_exc is not None:
            raise last_exc

    plugins.mkdir(parents=True, exist_ok=True)
    changed = []
    try:
        for name, source, digest in assets:
            target = plugins/name
            if target.exists() and hashlib.sha256(target.read_bytes()).hexdigest() == digest:
                continue
            previous = target.exists()
            if previous:
                backup_file(target)
            temporary = None
            try:
                with tempfile.NamedTemporaryFile(
                    dir=target.parent,
                    prefix=f'.{target.name}.',
                    suffix='.rcc.tmp',
                    delete=False,
                ) as handle:
                    temporary = Path(handle.name)
                shutil.copy2(source, temporary)
                if hashlib.sha256(temporary.read_bytes()).hexdigest() != digest:
                    raise OSError(name+': kopyalanan dosya doğrulanamadı.')
                os.replace(temporary, target)
                temporary = None
                changed.append((target, previous))
            finally:
                if temporary is not None:
                    try:
                        temporary.unlink(missing_ok=True)
                    except OSError:
                        pass
    except OSError:
        for target, previous in reversed(changed):
            if previous and active_backup is not None:
                shutil.copy2(active_backup/target.name, target)
            elif not previous:
                target.unlink(missing_ok=True)
        raise
    return 'Eklentiler hazır: '+', '.join(name for name, _, _ in assets)+'. Oyunu açabilirsin.'
