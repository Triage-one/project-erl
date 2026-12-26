"""Read the native rFactor 1 HUD fuel range, for the verified executable only.

The game's getter at 0x4A79E0 reads the player pointer at 0x738204,
multiplies fuel (+0x315C) by its own laps/litre (+0x2798), and truncates.
No writes, injected calls, hooks, memory scans or local consumption model.
"""
import ctypes as c
from ctypes import wintypes as w
import hashlib
import math
from pathlib import Path
import struct
import threading
import time

from game_config import game_directory

_HASH_LOCK = threading.Lock()
_EXE_HASH_CACHE = {}


def _cached_exe_sha256(executable):
    stat = executable.stat()
    key = (str(executable), stat.st_mtime_ns, stat.st_size)
    with _HASH_LOCK:
        cached = _EXE_HASH_CACHE.get(key)
    if cached is not None:
        return cached
    digest = hashlib.sha256(executable.read_bytes()).hexdigest()
    with _HASH_LOCK:
        if len(_EXE_HASH_CACHE) >= 32:
            _EXE_HASH_CACHE.clear()
        _EXE_HASH_CACHE[key] = digest
    return digest

EXE_SHA256 = '90ddaef10084c4ea607da5608f2e19551bdb7c4bba7b3092ebe5a077f31f3a04'
GETTER_ADDRESS = 0x4A79FF
GETTER_BYTES = bytes.fromhex('a104827300d9805c310000d91424d98098270000d9eed8d9dfe0f6c4057a22')
PLAYER_POINTER = 0x738204
FUEL_OFFSET = 0x315C
RANGE_OFFSET = 0x2798
DAMAGE_CODE = {
    0x4A5A61: bytes.fromhex('8b44240883f80c0f87b7010000ff2485305c4a00a1048273008b80641b0000'),
    0x47F220: bytes.fromhex('83b90c07000000740f80b94c070000007506b801000000c333c0c3'),
    0x47F240: bytes.fromhex('83b95007000000740f80b990070000007506b801000000c333c0c3'),
}


def damage_states(body, wings, engine):
    """Native DAMAGE_00..11 indices; keep severe parts red instead of blinking."""
    values = struct.unpack('<8i', body)
    result = {index: value if value in (1, 2) else 0
              for index, value in zip((0, 1, 2, 3, 4, 6, 7, 8), values)}
    for index, offset in ((9, 0), (10, 0x44)):
        model = struct.unpack_from('<I', wings, offset)[0]
        attached = wings[offset+0x40]
        result[index] = 2 if model != 0 and attached == 0 else 0
    threshold = struct.unpack_from('<d', engine, 0)[0]
    life = struct.unpack_from('<d', engine, 0x68)[0]
    elapsed = struct.unpack_from('<d', engine, 0x90)[0]
    result[11] = (2 if life <= 0 else 1 if elapsed <= threshold else 0) if all(
        math.isfinite(v) for v in (threshold, life, elapsed)) else None
    return result


class ProcessEntry(c.Structure):
    _fields_ = [('dwSize', w.DWORD), ('cntUsage', w.DWORD), ('th32ProcessID', w.DWORD),
                ('th32DefaultHeapID', c.c_size_t), ('th32ModuleID', w.DWORD),
                ('cntThreads', w.DWORD), ('th32ParentProcessID', w.DWORD),
                ('pcPriClassBase', w.LONG), ('dwFlags', w.DWORD), ('szExeFile', w.WCHAR*260)]


def native_laps(fuel, laps_per_litre, shared_fuel):
    if (not all(isinstance(v, (int, float)) and math.isfinite(v)
                for v in (fuel, laps_per_litre, shared_fuel)) or
            fuel < 0 or not 0 < laps_per_litre < 1000 or abs(fuel-shared_fuel) > .25):
        return None
    result = fuel*laps_per_litre
    return int(result) if 0 <= result < 100000 else None


class NativeFuelHUD:
    def __init__(self):
        self.kernel = k = c.WinDLL('kernel32', use_last_error=True)
        k.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
        k.OpenProcess.restype = w.HANDLE
        k.ReadProcessMemory.argtypes = [w.HANDLE, c.c_void_p, c.c_void_p, c.c_size_t, c.POINTER(c.c_size_t)]
        k.QueryFullProcessImageNameW.argtypes = [w.HANDLE, w.DWORD, w.LPWSTR, c.POINTER(w.DWORD)]
        k.CloseHandle.argtypes = [w.HANDLE]
        k.CreateToolhelp32Snapshot.argtypes = [w.DWORD, w.DWORD]
        k.CreateToolhelp32Snapshot.restype = w.HANDLE
        k.Process32FirstW.argtypes = [w.HANDLE, c.POINTER(ProcessEntry)]
        k.Process32NextW.argtypes = [w.HANDLE, c.POINTER(ProcessEntry)]
        self.handle = None
        self.retry_at = 0
        self.lap_fuel = None
        self.engine_life = None
        self.status = 'Oyun bekleniyor'

    def _read(self, address, size):
        buffer = c.create_string_buffer(size)
        received = c.c_size_t()
        if not self.kernel.ReadProcessMemory(self.handle, address, buffer, size, c.byref(received)) or received.value != size:
            raise OSError('Native HUD verisi okunamadi')
        return buffer.raw

    def _connect(self):
        if self.handle:
            return True
        if time.monotonic() < self.retry_at:
            return False
        self.retry_at = time.monotonic()+1
        snapshot = self.kernel.CreateToolhelp32Snapshot(2, 0)
        if not snapshot or snapshot == c.c_void_p(-1).value:
            return False
        pids = []
        try:
            entry = ProcessEntry()
            entry.dwSize = c.sizeof(entry)
            available = self.kernel.Process32FirstW(snapshot, c.byref(entry))
            while available:
                if entry.szExeFile.casefold() == 'rfactor.exe':
                    pids.append(entry.th32ProcessID)
                available = self.kernel.Process32NextW(snapshot, c.byref(entry))
        finally:
            self.kernel.CloseHandle(snapshot)
        if not pids:
            return False
        expected_exe = (game_directory()/'rFactor.exe').resolve()
        for pid in pids:
            self.handle = self.kernel.OpenProcess(0x1000 | 0x10, False, pid)
            if not self.handle:
                continue
            try:
                path, length = c.create_unicode_buffer(32768), w.DWORD(32768)
                if not self.kernel.QueryFullProcessImageNameW(self.handle, 0, path, c.byref(length)):
                    raise OSError('Oyun kimligi okunamadi')
                executable = Path(path.value).resolve()
                if executable != expected_exe:
                    raise ValueError('Yapilandirilmis oyun yolu eslesmedi')
                if _cached_exe_sha256(executable) != EXE_SHA256:
                    raise ValueError('Native HUD icin oyun surumu dogrulanmadi')
                if self._read(GETTER_ADDRESS, len(GETTER_BYTES)) != GETTER_BYTES:
                    raise ValueError('Native HUD kodu eslesmedi')
                for address, expected in DAMAGE_CODE.items():
                    if self._read(address, len(expected)) != expected:
                        raise ValueError('Native hasar gostergesi kodu eslesmedi')
                return True
            except (OSError, ValueError) as exc:
                self.status = str(exc)
                self.close()
        return False

    def read(self, shared_fuel):
        self.lap_fuel = None  # The game's own litres per lap, behind its range.
        if shared_fuel is None or not self._connect():
            return None
        try:
            pointer = struct.unpack('<I', self._read(PLAYER_POINTER, 4))[0]
            if not 0x10000 <= pointer <= 0x7fffffff-FUEL_OFFSET:
                return None
            fuel = struct.unpack('<f', self._read(pointer+FUEL_OFFSET, 4))[0]
            factor = struct.unpack('<f', self._read(pointer+RANGE_OFFSET, 4))[0]
            # A car/session switch during the read must not mix two vehicles.
            if struct.unpack('<I', self._read(PLAYER_POINTER, 4))[0] != pointer:
                return None
            result = native_laps(fuel, factor, shared_fuel)
            if result is not None:
                self.lap_fuel = 1/factor
            self.status = 'rFactor HUD' if result is not None else 'HUD verisi eslesmiyor'
            return result
        except OSError as exc:
            self.status = str(exc)
            self.close()
            return None

    def close(self):
        if self.handle:
            self.kernel.CloseHandle(self.handle)
            self.handle = None

    def read_damage(self, shared_fuel):
        # Remaining engine lifetime in the game's seconds; it wears faster
        # with high revs and hot oil, and the engine fails at zero.
        self.engine_life = None
        if shared_fuel is None or not self._connect():
            return None
        try:
            pointer = struct.unpack('<I', self._read(PLAYER_POINTER, 4))[0]
            if not 0x10000 <= pointer <= 0x7fffffff-FUEL_OFFSET:
                return None
            fuel = struct.unpack('<f', self._read(pointer+FUEL_OFFSET, 4))[0]
            if not math.isfinite(fuel) or abs(fuel-shared_fuel) > .25:
                return None
            body = self._read(pointer+0x1B64, 32)
            wings = self._read(pointer+0x11C0, 0x85)
            engine = self._read(0xAFC6C8+0x295C, 0x98)
            if struct.unpack('<I', self._read(PLAYER_POINTER, 4))[0] != pointer:
                return None
            life = struct.unpack_from('<d', engine, 0x68)[0]
            if math.isfinite(life):
                self.engine_life = max(0, life)
            return damage_states(body, wings, engine)
        except OSError as exc:
            self.status = str(exc)
            self.close()
            return None
