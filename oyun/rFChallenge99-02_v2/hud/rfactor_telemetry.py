"""Read-only adapter for dallongo/rFactorSharedMemoryMap release 2.0.0.0.

ABI reference (packed, Windows 32-bit long):
https://github.com/dallongo/rFactorSharedMemoryMap/blob/2.0.0.0/Include/rfSharedStruct.hpp
Only this release is supported; master has an incompatible versioned layout.
"""
import ctypes as c
from ctypes import wintypes as w
import math
import struct
import threading
import time

MAP_NAME = '$rFactorShared$'
SNAPSHOT_SIZE = 619
THROTTLE_OFFSET = 260
BRAKE_OFFSET = 264
TIME_OFFSET = 591
REALTIME_OFFSET = 618


def decode_ansi(raw):
    """Decode Windows ANSI/UTF-8 byte strings consistently across telemetry and mod parsers."""
    if not raw:
        return ''
    for encoding in ('utf-8-sig', 'mbcs', 'cp1254', 'latin-1'):
        try:
            return raw.decode(encoding)
        except (LookupError, UnicodeDecodeError):
            continue
    return raw.decode('latin-1', errors='replace')


def decode_pedals(data):
    if len(data) < SNAPSHOT_SIZE:
        raise ValueError('Eksik telemetri')
    if data[:8].startswith(b'3.0.'):
        raise ValueError('Eklenti surumu uyumsuz')
    throttle, brake = struct.unpack_from('<ff', data, THROTTLE_OFFSET)
    clock, = struct.unpack_from('<f', data, TIME_OFFSET)
    delta, = struct.unpack_from('<f', data, 0)
    if not all(math.isfinite(v) for v in (throttle, brake, clock, delta)):
        raise ValueError('Gecersiz telemetri')
    if not all(0 <= v <= 1 for v in (throttle, brake)):
        raise ValueError('Pedal degeri aralik disi')
    if data[REALTIME_OFFSET] not in (0, 1):
        raise ValueError('Eklenti duzeni uyumsuz')
    if not data[REALTIME_OFFSET]:
        return None, (clock, delta)
    return (brake, throttle), (clock, delta)


class _SharedMemoryHub:
    """Single-producer snapshot cache shared across all HUD overlay threads.

    Avoids 7 overlay threads each calling OpenFileMappingW/MapViewOfFile/UnmapViewOfFile/CloseHandle
    hundreds of times per second. Preserves the non-owning contract (handle is closed immediately
    after each refresh so a defunct game's mapping is never kept alive).
    """
    REFRESH_PERIOD_S = 1.0 / 120.0
    MISSING_BACKOFF_S = 0.05

    def __init__(self):
        self._lock = threading.Lock()
        self._kernel = None
        self._entries = {}

    def _ensure_kernel(self):
        if self._kernel is None:
            k = c.WinDLL('kernel32', use_last_error=True)
            k.OpenFileMappingW.argtypes = [w.DWORD, w.BOOL, w.LPCWSTR]
            k.OpenFileMappingW.restype = w.HANDLE
            k.MapViewOfFile.argtypes = [w.HANDLE, w.DWORD, w.DWORD, w.DWORD, c.c_size_t]
            k.MapViewOfFile.restype = c.c_void_p
            k.UnmapViewOfFile.argtypes = [c.c_void_p]
            k.CloseHandle.argtypes = [w.HANDLE]
            self._kernel = k
        return self._kernel

    @property
    def kernel(self):
        with self._lock:
            return self._ensure_kernel()

    def read_snapshot(self, name, min_size):
        """Return (status_code, bytes_or_none, ctypes_buf_or_none) where status_code is 'ok' | 'missing' | 'map_error' | 'updating'."""
        now = time.monotonic()
        with self._lock:
            kernel = self._ensure_kernel()
            entry = self._entries.get(name)
            if entry is not None:
                ts, status, raw, buf = entry
                ttl = self.MISSING_BACKOFF_S if status == 'missing' else self.REFRESH_PERIOD_S
                if (now - ts) < ttl and (status != 'ok' or (raw is not None and len(raw) >= min_size)):
                    return status, raw, buf

            capture_size = max(FULL_SNAPSHOT_SIZE, min_size)
            handle = kernel.OpenFileMappingW(4, False, name)
            if not handle:
                self._entries[name] = (now, 'missing', None, None)
                return 'missing', None, None

            pointer = None
            try:
                pointer = kernel.MapViewOfFile(handle, 4, 0, 0, capture_size)
                if not pointer:
                    pointer = kernel.MapViewOfFile(handle, 4, 0, 0, min_size)
                    capture_size = min_size
                if not pointer:
                    self._entries[name] = (now, 'map_error', None, None)
                    return 'map_error', None, None

                previous = c.string_at(pointer, capture_size)
                for _ in range(3):
                    data = c.string_at(pointer, capture_size)
                    if data == previous:
                        break
                    previous = data
                else:
                    self._entries[name] = (now, 'updating', None, None)
                    return 'updating', None, None

                buf = (c.c_char * len(data)).from_buffer_copy(data)
                self._entries[name] = (now, 'ok', data, buf)
                return 'ok', data, buf
            finally:
                if pointer:
                    kernel.UnmapViewOfFile(pointer)
                kernel.CloseHandle(handle)


_SHARED_MEMORY_HUB = _SharedMemoryHub()


class RFactorPedals:
    snapshot_size = SNAPSHOT_SIZE
    decode = staticmethod(decode_pedals)
    # When rFactor Dedicated.exe runs on the same PC, it also loads rFactorSharedMemoryMap.dll
    # and briefly overwrites $rFactorShared$ with inRealtime=0 every 500ms for ~11ms.
    # Hold in_car for 0.65s across transient 0/torn reads so HUDs never flicker open/closed,
    # and hold pedal samples for 0.25s so throttle/brake traces are not cut by gaps.
    IN_CAR_GRACE_S = 0.65
    PEDAL_HOLD_S = 0.25

    def __init__(self, name=MAP_NAME):
        self.name = name
        self.kernel = _SHARED_MEMORY_HUB.kernel
        self.stamp = None
        self.updated = 0
        self._last_in_car_at = 0.0
        self._last_values = None
        self._last_raw_snapshot = None
        self._last_scoring_frame = None
        self._last_scoring_at = 0.0
        self.raw_snapshot = None
        self.status = 'rFactor bekleniyor'
        self.in_car = False

    def _hold_scoring_frame(self, frame, has_player, now=None):
        """Hold last valid player scoring snapshot across brief Dedicated overwrites."""
        now = time.monotonic() if now is None else now
        if has_player and frame is not None:
            self._last_scoring_frame = frame
            self._last_scoring_at = now
            return frame
        if (self._last_scoring_frame is not None and
                (now - self._last_scoring_at) < self.IN_CAR_GRACE_S):
            return self._last_scoring_frame
        self._last_scoring_frame = None
        return frame

    def _clear_scoring_hold(self):
        self._last_scoring_frame = None
        self._last_scoring_at = 0.0

    def _handle_transient_dropout(self, now, status):
        if self.in_car and (now - self._last_in_car_at) < self.IN_CAR_GRACE_S:
            if (type(self) is RFactorPedals and self._last_values is not None and
                    self._last_raw_snapshot is not None and
                    (now - self._last_in_car_at) < self.PEDAL_HOLD_S):
                self.raw_snapshot = self._last_raw_snapshot
                return self._last_values
            return None
        self.in_car = False
        self.stamp = None
        self._last_values = None
        self._last_raw_snapshot = None
        self._clear_scoring_hold()
        self.status = status
        return None

    def copy_snapshot(self, pointer):
        return c.string_at(pointer, self.snapshot_size)

    def _decode_and_update(self, data):
        self.raw_snapshot = data
        values, stamp = self.decode(data)
        now = time.monotonic()
        if values is None:
            return self._handle_transient_dropout(now, 'Piste cik / surusu baslat')
        if stamp != self.stamp:
            self.stamp, self.updated = stamp, now
        if now - self.updated > 1.5:
            # The plugin writes inRealtime only from its update callbacks;
            # after ExitRealtime they can stop with the flag still set, so
            # frozen telemetry means the monitor/garage (or a pause).
            self.in_car = False
            self._last_in_car_at = 0.0
            self._last_values = None
            self._last_raw_snapshot = None
            self._clear_scoring_hold()
            self.status = 'Telemetri duraklatildi'
            return None
        self.in_car = True
        self._last_in_car_at = now
        self._last_values = values
        self._last_raw_snapshot = data
        self.status = 'rF'
        return values

    def read(self):
        # Open existing mapping only: never create a fake producer or keep a
        # defunct game's mapping alive between frames/restarts.
        self.raw_snapshot = None
        if self.kernel is _SHARED_MEMORY_HUB.kernel:
            status, cached, buf = _SHARED_MEMORY_HUB.read_snapshot(self.name, self.snapshot_size)
            if status == 'missing':
                self.stamp = None
                self.in_car = False
                self._clear_scoring_hold()
                self.status = 'rFactor / eklenti bekleniyor'
                return None
            if status == 'map_error':
                return self._handle_transient_dropout(time.monotonic(), 'Telemetri acilamadi')
            if status == 'updating' or cached is None or buf is None:
                return self._handle_transient_dropout(time.monotonic(), 'Telemetri guncelleniyor')
            try:
                if type(self).copy_snapshot is RFactorPedals.copy_snapshot:
                    data = cached[:self.snapshot_size]
                else:
                    data = self.copy_snapshot(c.addressof(buf))
                return self._decode_and_update(data)
            except ValueError as exc:
                return self._handle_transient_dropout(time.monotonic(), str(exc))

        handle = self.kernel.OpenFileMappingW(4, False, self.name)
        if not handle:
            self.stamp = None
            self.in_car = False
            self._clear_scoring_hold()
            self.status = 'rFactor / eklenti bekleniyor'
            return None
        pointer = None
        try:
            pointer = self.kernel.MapViewOfFile(handle, 4, 0, 0, self.snapshot_size)
            if not pointer:
                raise ValueError('Telemetri acilamadi')
            # The plugin has no seqlock. Retry if producer changed the snapshot
            # during the read rather than display a mixed frame.
            previous = self.copy_snapshot(pointer)
            for _ in range(3):
                data = self.copy_snapshot(pointer)
                if data == previous:
                    break
                previous = data
            else:
                return self._handle_transient_dropout(time.monotonic(), 'Telemetri guncelleniyor')
            return self._decode_and_update(data)
        except ValueError as exc:
            return self._handle_transient_dropout(time.monotonic(), str(exc))
        finally:
            if pointer:
                self.kernel.UnmapViewOfFile(pointer)
            self.kernel.CloseHandle(handle)


def decode_frame(data):
    pedals, stamp = decode_pedals(data)
    if pedals is None:
        return None, stamp
    def f(offset):
        return struct.unpack_from('<f', data, offset)[0]
    def name(offset):
        return decode_ansi(data[offset:offset+64].split(b'\0', 1)[0])
    frame = dict(track=name(76), vehicle=name(12), lap=struct.unpack_from('<i', data, 4)[0],
                 lap_start=f(8), time=f(591), track_length=f(603), distance=f(603), speed=f(236)*3.6,
                 gear=struct.unpack_from('<i', data, 240)[0], rpm=f(244),
                 throttle=pedals[1]*100, brake=pedals[0]*100, steering=f(268),
                 x=f(140), y=f(144), z=f(148), session=struct.unpack_from('<i', data, 587)[0])
    # Packed rfShared 2.0.0.0: current fuel, current rev limit and hot pressures.
    # These are measured channels, not a reconstruction of a full garage setup.
    frame['fuel_liters'] = f(280) if math.isfinite(f(280)) and f(280) >= 0 else None
    frame['engine_max_rpm'] = f(284) if math.isfinite(f(284)) and f(284) > 0 else None
    frame['tire_pressure_kpa'] = [
        value if math.isfinite(value) and value > 0 else None
        for value in (f(347 + 67*i) for i in range(4))]
    if not all(math.isfinite(v) for v in frame.values() if isinstance(v, (int, float))):
        raise ValueError('Gecersiz telemetri cercevesi')
    if not -1 <= frame['gear'] <= 20 or not 0 <= frame['speed'] <= 1500:
        raise ValueError('Telemetri aralik disi')
    return frame, stamp


class RFactorTelemetry(RFactorPedals):
    decode = staticmethod(decode_frame)


# Packed release 2.0.0.0 rfShared/rfVehicleInfo, Windows long = 4 bytes.
VEHICLE_OFFSET = 735
VEHICLE_SIZE = 304
FULL_SNAPSHOT_SIZE = VEHICLE_OFFSET + 128 * VEHICLE_SIZE


def decode_session(data):
    if len(data) < FULL_SNAPSHOT_SIZE:
        raise ValueError('Eksik çoklu araç telemetrisi')
    local, stamp = decode_frame(data)
    count = struct.unpack_from('<i', data, 607)[0]
    if not 0 <= count <= 128:
        raise ValueError('Geçersiz araç sayısı')
    def name(offset, length):
        return decode_ansi(data[offset:offset+length].split(b'\0', 1)[0])
    player = name(619, 32) or 'Ben'
    if local is not None:
        local['in_pits'] = None
        for index in range(count):
            offset = VEHICLE_OFFSET + index * VEHICLE_SIZE
            if data[offset+148] == 1 and data[offset+150] in (0, 1):
                local['in_pits'] = bool(data[offset+150])
                player_dist = struct.unpack_from('<f', data, offset+100)[0]
                if math.isfinite(player_dist):
                    local['distance'] = player_dist
                break
    frames = []
    if local is not None:
        frames.append(dict(local, driver=player, driver_id='player', is_player=True))
    for index in range(count):
        offset = VEHICLE_OFFSET + index * VEHICLE_SIZE
        if data[offset+148]:  # isPlayer
            continue
        driver, vehicle = name(offset, 32), name(offset+32, 64)
        if not driver:
            continue
        clock = struct.unpack_from('<f', data, 591)[0]
        lap_start = struct.unpack_from('<f', data, offset+200)[0]
        distance = struct.unpack_from('<f', data, offset+100)[0]
        speed = struct.unpack_from('<f', data, offset+300)[0]*3.6
        x, y, z = struct.unpack_from('<fff', data, offset+204)
        if not all(math.isfinite(v) for v in (clock, lap_start, distance, speed, x, y, z)):
            continue  # Original bytes remain in the recording for diagnosis.
        frames.append(dict(track=name(76, 64), vehicle=vehicle,
            session=struct.unpack_from('<i', data, 587)[0],
            lap=struct.unpack_from('<h', data, offset+96)[0]+1,
            lap_start=lap_start, time=clock, distance=distance, speed=speed,
            x=x, y=y, z=z, throttle=None, brake=None, gear=None,
            driver=driver, driver_id='remote:'+driver+'|'+vehicle, is_player=False))
    return frames, stamp


class RFactorSessionTelemetry(RFactorPedals):
    snapshot_size = FULL_SNAPSHOT_SIZE
    decode = staticmethod(decode_session)


def decode_delta_frame(data):
    """Read the player's scoring lapDist, not rfShared.lapDist (track length)."""
    if len(data) < FULL_SNAPSHOT_SIZE:
        raise ValueError('Eksik delta telemetrisi')
    count = struct.unpack_from('<i', data, 607)[0]
    if not 0 <= count <= 128:
        raise ValueError('Gecersiz arac sayisi')
    for index in range(count):
        offset = VEHICLE_OFFSET + index * VEHICLE_SIZE
        if data[offset+148] != 1:
            continue
        return decode_delta_player(data, offset)
    # Never substitute the circuit length when player scoring is unavailable.
    _, stamp = decode_pedals(data)
    return None, stamp


def decode_delta_player(data, offset):
    """Decode only channels needed by the HUD from a verified player row."""
    _, stamp = decode_pedals(data)
    if not data[REALTIME_OFFSET]:
        return None, stamp
    def f(at):
        return struct.unpack_from('<f', data, at)[0]
    def name(at):
        return decode_ansi(data[at:at+64].split(b'\0', 1)[0])
    frame = dict(track=name(76), vehicle=name(12), time=f(591),
                 session=struct.unpack_from('<i', data, 587)[0],
                 distance=f(offset+100), lap_start=f(offset+200),
                 lap=struct.unpack_from('<h', data, offset+96)[0],
                 track_length=f(603), in_pits=bool(data[offset+150]),
                 control=struct.unpack_from('<b', data, offset+149)[0])
    frame.update(physics_lap=struct.unpack_from('<i', data, 4)[0],
                 physics_lap_start=f(8), scoring_lap_start=f(offset+200),
                 scoring_age=f(0), x=f(140), y=f(144), z=f(148))
    if (data[offset+150] not in (0, 1) or
            not all(math.isfinite(frame[key]) for key in ('time', 'distance', 'lap_start', 'track_length'))):
        raise ValueError('Gecersiz delta telemetrisi')
    raw_sector = struct.unpack_from('<b', data, offset+98)[0]
    frame['sector'] = {0: 3, 1: 1, 2: 2}.get(raw_sector)
    for key, relative in [('sector1', 136), ('sector2', 140),
                          ('last_sector1', 124), ('last_sector2', 128), ('last_lap_time', 132),
                          ('best_lap_time', 120)]:
        value = f(offset+relative)
        frame[key] = value if math.isfinite(value) and value > 0 else None
    return frame, stamp


class RFactorDeltaTelemetry(RFactorPedals):
    snapshot_size = FULL_SNAPSHOT_SIZE

    def __init__(self, name=MAP_NAME):
        super().__init__(name)
        self.player_index = None
        self.cached_bytes = None
        self.cached_decoded = None

    def copy_snapshot(self, pointer):
        # Copy 619 + 304 bytes instead of the entire 128-car map. Verify the
        # cached player row on every read: scoring can reorder the field.
        header = c.string_at(pointer, SNAPSHOT_SIZE)
        count = struct.unpack_from('<i', header, 607)[0]
        if not 0 <= count <= 128 or not header[REALTIME_OFFSET]:
            return header
        index = self.player_index
        def own(i):
            return c.string_at(pointer+VEHICLE_OFFSET+i*VEHICLE_SIZE+148, 1) == b'\x01'
        if index is None or index >= count or not own(index):
            index = next((i for i in range(count) if own(i)), None)
            self.player_index = index
        return header if index is None else header+c.string_at(pointer+VEHICLE_OFFSET+index*VEHICLE_SIZE, VEHICLE_SIZE)

    def decode(self, data):
        if data == self.cached_bytes:
            frame, stamp = self.cached_decoded
        else:
            count = struct.unpack_from('<i', data, 607)[0]
            if not 0 <= count <= 128:
                raise ValueError('Gecersiz arac sayisi')
            if len(data) == SNAPSHOT_SIZE+VEHICLE_SIZE and data[SNAPSHOT_SIZE+148] == 1:
                result = decode_delta_player(data, SNAPSHOT_SIZE)
            else:
                _, stamp = decode_pedals(data)
                result = None, stamp
            self.cached_bytes, self.cached_decoded = data, result
            frame, stamp = result
        if frame is not None:
            return self._hold_scoring_frame(frame, True), stamp
        if len(data) >= SNAPSHOT_SIZE and data[REALTIME_OFFSET] == 1:
            held = self._hold_scoring_frame(None, False)
            if held is not None:
                return held, stamp
        return None, stamp
