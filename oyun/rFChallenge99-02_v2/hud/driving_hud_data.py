"""Only the measured channels needed by the compact driving HUD."""
import math
import struct
import time

from rfactor_telemetry import RFactorDeltaTelemetry, SNAPSHOT_SIZE, VEHICLE_SIZE, decode_pedals

# Approximate shift-light band, not the cockpit's verified native thresholds.
# Keep idle RPM out of the light sequence; use the measured car's rev limit.
SHIFT_LIGHT_RATIOS = (.80, .82, .84, .86, .88, .90, .92, .94, .96, .98)


def decode_driving(data):
    _, stamp = decode_pedals(data)
    if not data[618]:
        return None, stamp
    speed, gear, rpm = struct.unpack_from('<fif', data, 236)
    limit = struct.unpack_from('<f', data, 284)[0]
    if not math.isfinite(speed) or not 0 <= speed*3.6 <= 1500 or not -1 <= gear <= 20:
        raise ValueError('Gecersiz hiz veya vites')
    return dict(speed=speed*3.6, gear=gear,
                rpm=rpm if math.isfinite(rpm) and rpm >= 0 else None,
                limit=limit if math.isfinite(limit) and limit > 0 else None), stamp


class RFactorDrivingHUD(RFactorDeltaTelemetry):
    """Header channels plus the player's scoring row for lap times."""
    def __init__(self):
        super().__init__()
        self._last_lap_info = None
        self._last_lap_at = 0.0

    def _clear_scoring_hold(self):
        super()._clear_scoring_hold()
        self._last_lap_info = None
        self._last_lap_at = 0.0

    def decode(self, data):
        driving, stamp = decode_driving(data[:SNAPSHOT_SIZE])
        if driving is None:
            return None, stamp
        try:
            player = super().decode(data)[0]
        except ValueError:
            player = None  # a bad scoring row must not hide gear and speed
        now = time.monotonic()
        fresh_player = len(data) == SNAPSHOT_SIZE + VEHICLE_SIZE and data[SNAPSHOT_SIZE + 148] == 1
        if player is not None and fresh_player:
            lap_info = {key: player[key] for key in ('time', 'lap_start', 'best_lap_time')}
            self._last_lap_info = lap_info
            self._last_lap_at = now
            driving.update(lap_info)
        elif self._last_lap_info is not None and (now - self._last_lap_at) < self.IN_CAR_GRACE_S:
            # Hold lap times smoothly across brief same-PC Dedicated scoring overwrites.
            held = dict(self._last_lap_info)
            if held.get('time') is not None:
                held['time'] = held['time'] + (now - self._last_lap_at)
            driving.update(held)
        elif player is not None:
            driving.update({key: player[key] for key in ('time', 'lap_start', 'best_lap_time')})
        return driving, stamp


def display_laps(frame):
    """Running time of the current lap and the game's best lap."""
    if frame is None or frame.get('lap_start') is None:
        return None, None
    current = frame['time']-frame['lap_start']
    return (current if current >= 0 else None), frame['best_lap_time']


def display_driving(frame):
    if frame is None:
        return '--', '--', 0
    gear = {-1: 'R', 0: 'N'}.get(frame['gear'], str(frame['gear']))
    rpm, limit = frame['rpm'], frame['limit']
    lights = sum(rpm >= limit*ratio for ratio in SHIFT_LIGHT_RATIOS) if rpm is not None and limit is not None else 0
    return gear, str(round(frame['speed'])), lights
