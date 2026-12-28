"""Read the verified game's pit menu; the game retains all input handling."""
import math
import struct

from native_fuel_hud import NativeFuelHUD, PLAYER_POINTER, FUEL_OFFSET
from rfactor_telemetry import RFactorPedals, decode_ansi

MENU_MODE = 0xA99FEC
VEHICLE_POINTER = 0x73820C
ROWS_OFFSET = 0x1FB8
# The request toggle at 0x550540 uses this menu object's +0x7E4 state:
# 0 = no request, 1 = requested; 2/3 = pit service states, 4 = finished.
REQUEST_OFFSET = ROWS_OFFSET+0x7E4
ROW_COUNT = 28
ROW_SIZE = 64
LABELS = ('STOP / GO', 'YAKIT', 'LASTİK', 'ÖN LASTİKLER', 'ARKA LASTİKLER',
          'SOL LASTİKLER', 'SAĞ LASTİKLER', 'ÖN SOL LASTİK', 'ÖN SAĞ LASTİK',
          'ARKA SOL LASTİK', 'ARKA SAĞ LASTİK', 'ÖN AYAR', 'ARKA AYAR',
          'ÖN AERO', 'ARKA AERO', 'SÜRÜCÜ', 'WEDGE', 'AYAR', 'TRACK BAR',
          'ÖN SOL BASINÇ', 'ÖN SAĞ BASINÇ', 'ARKA SOL BASINÇ', 'ARKA SAĞ BASINÇ',
          'ÖN SOL TAKOZ', 'ÖN SAĞ TAKOZ', 'ARKA SOL TAKOZ', 'ARKA SAĞ TAKOZ', 'TAMİR')
PIT_CODE = {
    0x550540: bytes.fromhex('568bf18b86e407000083e800740a83e8017456'),
    0x5501E0: bytes.fromhex('83ec18568bf18b4c24200fbe41083986e4070000'),
    0x507AB0: bytes.fromhex('833df0989a0008568bf1745e'),
    0x4A5D00: bytes.fromhex('8b150c827300565781c2b81f0000'),
    0x54CBD0: bytes.fromhex('568b7424088d46fe83f808578bf9'),
    0x54CC30: bytes.fromhex('568b7424088d46fe83f808578bf9'),
}


def decode_rows(data, selected):
    if len(data) < ROW_COUNT*ROW_SIZE+128 or not 0 <= selected < ROW_COUNT:
        raise ValueError('Eksik veya gecersiz pit menusu')
    rows = []
    for index in range(ROW_COUNT):
        offset = index*ROW_SIZE
        count, choice = struct.unpack_from('<2i', data, offset+40)
        visible, wrap, locked = data[offset+52:offset+55]
        if any(value not in (0, 1) for value in (visible, wrap, locked)):
            raise ValueError('Pit menu duzeni eslesmiyor')
        if not visible:
            continue
        if not 1 <= count <= 100000 or not 0 <= choice < count:
            raise ValueError('Pit secimi aralik disi')
        raw = data[offset+55:offset+55+96].split(b'\0', 1)[0]
        if not raw or any(value < 32 for value in raw):
            raise ValueError('Pit degeri henuz hazir degil')
        rows.append(dict(index=index, label=LABELS[index],
                         value=decode_ansi(raw),
                         editable=count > 1 and not locked, selected=index == selected))
    return rows


def visible_rows(frame, maximum=8):
    rows = frame['rows']
    selected = next((i for i, row in enumerate(rows) if row['selected']), 0)
    start = min(max(0, selected-maximum//2), max(0, len(rows)-maximum))
    return rows[start:start+maximum]


class NativePitMenu(NativeFuelHUD):
    def __init__(self):
        super().__init__()
        self.verified = False

    def close(self):
        super().close()
        self.verified = False

    def read_menu(self, shared_fuel):
        if not self._connect():
            return None
        try:
            if not self.verified:
                for address, expected in PIT_CODE.items():
                    if self._read(address, len(expected)) != expected:
                        raise ValueError('Pit menu kodu eslesmedi')
                self.verified = True
            mode, selected = struct.unpack('<2i', self._read(MENU_MODE, 8))
            if not 0 <= mode <= 6:
                raise ValueError('Pit menu modu gecersiz')
            # Only this tiny mode read is needed while the pit menu is closed.
            if mode != 2:
                return dict(open=False, rows=[])
            player = struct.unpack('<I', self._read(PLAYER_POINTER, 4))[0]
            vehicle = struct.unpack('<I', self._read(VEHICLE_POINTER, 4))[0]
            if player != vehicle or not 0x10000 <= player <= 0x7fffffff-FUEL_OFFSET:
                return None
            request = struct.unpack('<i', self._read(player+REQUEST_OFFSET, 4))[0]
            if request not in range(5):
                raise ValueError('Pit talep durumu gecersiz')
            if request not in (1, 2, 3):
                return dict(open=False, rows=[])
            fuel = struct.unpack('<f', self._read(player+FUEL_OFFSET, 4))[0]
            if not math.isfinite(fuel) or abs(fuel-shared_fuel) > .25:
                return None
            data = self._read(vehicle+ROWS_OFFSET, ROW_COUNT*ROW_SIZE+128)
            # Discard changing selections/settings instead of mixing frames.
            if data != self._read(vehicle+ROWS_OFFSET, len(data)):
                return None
            if self._read(MENU_MODE, 8) != struct.pack('<2i', mode, selected):
                return None
            if struct.unpack('<I', self._read(VEHICLE_POINTER, 4))[0] != vehicle:
                return None
            if struct.unpack('<I', self._read(PLAYER_POINTER, 4))[0] != player:
                return None
            if struct.unpack('<i', self._read(player+REQUEST_OFFSET, 4))[0] != request:
                return None
            rows = decode_rows(data, selected)
            return dict(open=bool(rows), rows=rows)
        except OSError as exc:
            self.status = str(exc)
            self.close()
            return None
        except ValueError as exc:
            self.status = str(exc)
            return None


class RFactorPitMenu(RFactorPedals):
    def __init__(self):
        super().__init__()
        self.native = NativePitMenu()

    def read(self):
        frame = super().read()
        if frame is None:
            if not self.in_car:
                self.native.close()
            return None
        if self.raw_snapshot is None or len(self.raw_snapshot) < 284:
            return None
        fuel = struct.unpack_from('<f', self.raw_snapshot, 280)[0]
        if not math.isfinite(fuel) or fuel < 0:
            return None
        return self.native.read_menu(fuel)

    def close(self):
        self.native.close()
