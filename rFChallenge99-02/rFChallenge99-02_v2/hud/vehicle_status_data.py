"""Measured local vehicle temperatures and fuel; no inferred tyre compounds."""
import math
import statistics
import struct

from rfactor_telemetry import RFactorPedals, decode_ansi, decode_pedals
from native_fuel_hud import NativeFuelHUD
from engine_lifetime import EngineLifetimes
from game_config import game_directory


def decode_vehicle_status(data):
    _, stamp = decode_pedals(data)
    if not data[618]:
        return None, stamp
    def measured(offset, nonnegative=False):
        value = struct.unpack_from('<f', data, offset)[0]
        return value if math.isfinite(value) and (not nonnegative or value >= 0) else None
    def wheel_celsius(offset):
        # This game's live wheel channels are Kelvin despite the old SDK's
        # Celsius comments. Engine water/oil channels are already Celsius.
        value = measured(offset, nonnegative=True)
        return value-273.15 if value is not None and value > 0 else None
    wheels = []
    for index in range(4):
        base = 319+67*index
        # SDK supplies left/centre/right across the tread. Left-side wheels
        # therefore need reversing to present inside/centre/outside uniformly.
        temperatures = tuple(wheel_celsius(base+32+4*j) for j in range(3))
        if index in (0, 2):
            temperatures = temperatures[::-1]
        wear = measured(base+44, nonnegative=True)
        wheels.append(dict(temperatures=temperatures, brake=wheel_celsius(base+24),
                           flat=data[base+65] == 1, detached=data[base+66] == 1,
                           remaining=wear if wear is not None and wear <= 1 else None))
    return dict(wheels=wheels, water=measured(248), oil=measured(252),
                fuel=measured(280, nonnegative=True), lap=struct.unpack_from('<i', data, 4)[0],
                session=struct.unpack_from('<i', data, 587)[0],
                track=decode_ansi(data[76:140].split(b'\0', 1)[0]),
                vehicle=decode_ansi(data[12:76].split(b'\0', 1)[0])), stamp


class LapFuel:
    """Median litres of the last three complete laps, measured from the fuel level.

    Only a lap watched from line to line counts: the lap the HUD joined
    mid-way, a lap with refuelling and a lap-counter jump are not measured.
    The median drops a single slow (yellow flag) or unusual lap without thresholds.
    """
    def __init__(self):
        self.lap = self.start = self.previous = self.used = None
        self.laps = []

    def update(self, lap, fuel):
        if lap is None or fuel is None:
            return self.used
        refuelled = self.previous is not None and fuel > self.previous+.05
        self.previous = fuel
        if self.lap is None or lap != self.lap+1:
            # First sight, new session or a skipped lap: wait for the next line crossing.
            if lap != self.lap:
                self.lap, self.start = lap, None
        else:
            if self.start is not None and 0 < self.start-fuel:
                self.laps = (self.laps+[self.start-fuel])[-3:]
                self.used = statistics.median(self.laps)
            self.lap, self.start = lap, fuel
        if refuelled:
            self.start = None
        return self.used


class RFactorVehicleStatus(RFactorPedals):
    decode = staticmethod(decode_vehicle_status)

    def __init__(self):
        super().__init__()
        self.native_hud = NativeFuelHUD()
        self.lap_fuel = LapFuel()
        self.lifetimes = EngineLifetimes(game_directory())
        self.context = None
        self.last_life = self.full_life = None

    def read(self):
        frame = super().read()
        if frame is None:
            if not self.in_car:
                self.native_hud.close()
            return None
        context = (frame['track'], frame['vehicle'], frame['session'])
        if context != self.context:
            self.context = context
            self.lap_fuel = LapFuel()
            self.last_life = self.full_life = None
        native_laps = self.native_hud.read(frame['fuel'])
        used = self.lap_fuel.update(frame['lap'], frame['fuel'])
        # Prefer the measured laps; the game's own estimate only until one exists.
        if used is not None and frame['fuel'] is not None:
            frame['fuel_per_lap'] = used
            frame['fuel_laps'] = int(frame['fuel']/used)
        else:
            frame['fuel_per_lap'] = self.native_hud.lap_fuel
            frame['fuel_laps'] = native_laps
        frame['damage'] = self.native_hud.read_damage(frame['fuel'])
        frame['engine_life'] = life = self.native_hud.engine_life
        # The running install may change between sessions (F1 Challenge, 2006 mod...).
        game = game_directory().resolve()
        if self.lifetimes.game != game:
            self.lifetimes = EngineLifetimes(game)
        frame['engine_health'] = self.engine_health(life, self.lifetimes.lookup(frame['vehicle']))
        return frame

    def engine_health(self, life, nominal=None):
        """Fraction of this engine's lifetime that remains.

        The game does not keep the new-engine lifetime. It only ever falls,
        so a rise means a fresh engine. The car's average lifetime from its
        engine file is the lower bound of 100 %, so a HUD started mid-stint
        no longer calls a worn engine 100 %. Without that file the first
        value seen counts as 100 %.
        """
        if life is None:
            return None
        if self.last_life is None or life > self.last_life:
            self.full_life = max(life, nominal or 0)
        self.last_life = life
        return life/self.full_life if self.full_life > 0 else 0

    def close(self):
        self.native_hud.close()


def temperature_text(value):
    return '--' if value is None else str(round(value))


def average_tyre_temperature(temperatures):
    # Average raw measurements before rounding; missing zones stay unknown.
    if len(temperatures) != 3 or any(v is None or not math.isfinite(v) for v in temperatures):
        return None
    return sum(temperatures)/3


def thermal_color(value):
    """Absolute Celsius palette, not a claim about compound optimum or grip."""
    if value is None or not math.isfinite(value):
        return '#263442'
    stops = ((40, '#4679dd'), (70, '#3dc4d2'), (100, '#edcf62'),
             (130, '#ed8c45'), (160, '#ed405b'))
    value = max(40, min(160, round(value)))
    for (low, a), (high, b) in zip(stops, stops[1:]):
        if value <= high:
            fraction = (value-low)/(high-low)
            return '#'+''.join(f'{round(int(a[i:i+2],16)*(1-fraction)+int(b[i:i+2],16)*fraction):02x}'
                              for i in (1, 3, 5))
    return stops[-1][1]
