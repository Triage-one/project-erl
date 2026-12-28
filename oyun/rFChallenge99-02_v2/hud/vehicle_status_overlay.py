"""Compact vehicle-status prototype, using real local telemetry only."""
import ctypes as c
from ctypes import wintypes as w
import time

from desktop_ui import tk
from delta_overlay import DeltaOverlay
from delta_runtime import TelemetryFeed, log_overlay_error
from game_visibility import GameForeground
from hud_geometry import HUD_BACKGROUND, rounded_points
from hud_layout import active_monitor_rect, has_saved_position, panel_position, save_panel_position
from vehicle_status_data import RFactorVehicleStatus, temperature_text, thermal_color, average_tyre_temperature


class VehicleStatusOverlay:
    configure_item = DeltaOverlay.configure_item
    apply_lock_style = DeltaOverlay.apply_lock_style
    set_locked = DeltaOverlay.set_locked
    right_click_close = DeltaOverlay.right_click_close
    click_close = DeltaOverlay.click_close
    drag_start = DeltaOverlay.drag_start
    drag_move = DeltaOverlay.drag_move

    def __init__(self, root, managed=False, locked=False):
        self.root = root
        self.managed = bool(managed)
        self.locked = bool(locked)
        self.closed = False
        self.feed = None
        self.update_id = None
        self.auto_hidden = False
        self.raise_at = 0
        self.style_cache = {}
        self.life_coords = {}
        self._monitor_rect = active_monitor_rect(root.winfo_screenwidth(), root.winfo_screenheight())
        self.width = min(405, max(320, round(self._monitor_rect[2]*.1854)))
        self.scale = s = self.width/356
        self.height = round(194*s)
        root.title('Arac durumu HUD')
        root.overrideredirect(True)
        root.attributes('-topmost', True)
        root.attributes('-transparentcolor', '#010203')
        root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        self.canvas = cv = tk.Canvas(root, width=self.width, height=self.height, bg='#010203', highlightthickness=0)
        cv.pack()
        small = ('Verdana', -round(9*s), 'bold')
        normal = ('Verdana', -round(11*s), 'bold')
        number = ('Verdana', -round(13*s), 'bold')
        background = cv.create_polygon(*rounded_points(0, 0, 356, 194, 7), fill=HUD_BACKGROUND, outline='')
        def label(x, y, text, font=small, color='#8999ab', anchor='w'):
            return cv.create_text(x, y, text=text, fill=color, font=font, anchor=anchor)
        cv.create_line(286, 40, 286, 213, fill='#2a3643')
        car_start = cv.find_all()[-1]
        # Narrow, continuous body with the game's straight suspension bars.
        body, edge = '#344657', '#a0b0bf'
        self.damage_parts = {}
        self.damage_parts[9] = (cv.create_rectangle(130, 50, 210, 62, fill='#586a7c', outline=''), '#586a7c')
        cv.create_polygon(166, 62, 174, 62, 178, 100, 198, 123,
                          198, 158, 186, 174, 180, 184, 180, 199,
                          160, 199, 160, 184, 154, 174, 142, 158,
                          142, 123, 162, 100, fill=body, outline='')
        for index, coords in (
                (0, (166, 62, 174, 62, 178, 100, 162, 100)),
                (2, (142, 123, 165, 110, 165, 158, 142, 158)),
                (7, (198, 123, 175, 110, 175, 158, 198, 158)),
                (4, (142, 158, 198, 158, 186, 174, 180, 184, 180, 199,
                     160, 199, 160, 184, 154, 174)),
                (11, (166, 140, 174, 140, 175, 158, 165, 158))):
            self.damage_parts[index] = (cv.create_polygon(*coords, fill=body, outline=''), body)
        cv.create_oval(164, 108, 176, 130, fill=HUD_BACKGROUND, outline=edge)
        # Each arm joins the wheel to the body with one horizontal line.
        for index, coords in (
                (1, (137, 90, 161, 90)),
                (8, (179, 90, 203, 90)),
                (3, (137, 179, 155, 179)),
                (6, (185, 179, 203, 179))):
            self.damage_parts[index] = (cv.create_line(*coords, fill=edge, width=3,
                                                      joinstyle='round', capstyle='round'), edge)
        # The body meets the rear wing directly, without a separate shaft.
        self.damage_parts[10] = (cv.create_rectangle(136, 199, 204, 209, fill='#586a7c', outline=''), '#586a7c')
        # Keep the car's dimensions while closing the narrower left column.
        for item in cv.find_all():
            if item > car_start:
                cv.move(item, -24, 0)
        self.tire_life = []
        self.tire_text = []
        self.tire_frames = []
        self.temperature_cells = []
        self.wheel_items = []
        for index, title in enumerate(('\u00d6N SOL', '\u00d6N SA\u011e', 'ARKA SOL', 'ARKA SA\u011e')):
            x = 8 if index % 2 == 0 else 208
            y = 49 if index < 2 else 158
            label(x+35, y, title, anchor='center')
            cells = [cv.create_polygon(*rounded_points(x+13, y+14, x+57, y+38, 3), fill='#1e2c3a', outline='')]
            values = [label(x+35, y+26, '--\u00b0C', ('Verdana', -round(12*s), 'bold'), '#eef2f7', 'center')]
            brake = label(x+35, y+52, 'FREN --\u00b0', ('Verdana', -round(10*s), 'bold'), '#d9e3ee', 'center')
            self.wheel_items.append((values, brake))
            self.temperature_cells.append(cells)
            tx = 92 if index % 2 == 0 else 178
            ty = 76 if index < 2 else 165
            self.tire_frames.append(cv.create_polygon(*rounded_points(tx-2, ty-2, tx+24, ty+28, 4), fill='#0a1017', outline='#67798a'))
            bar = cv.create_rectangle(tx, ty+2, tx+22, ty+24, fill='#20e878', outline='', state='hidden')
            self.tire_life.append((bar, tx, ty+2, tx+22, ty+24))
            self.tire_text.append(label(tx+11, ty+13, '', small, '#0a1017', 'center'))
        label(319, 48, 'SU', anchor='center')
        self.water = label(319, 65, '--\u00b0C', number, '#eef2f7', 'center')
        cv.create_line(295, 82, 343, 82, fill='#2a3643')
        label(319, 95, 'YA\u011e', anchor='center')
        self.oil = label(319, 112, '--\u00b0C', number, '#eef2f7', 'center')
        cv.create_line(295, 129, 343, 129, fill='#2a3643')
        label(319, 142, 'YAKIT', anchor='center')
        self.fuel = label(319, 159, '-- L', number, '#20e878', 'center')
        self.fuel_laps = label(319, 177, '-- TUR', small, '#aab8c8', 'center')
        self.lap_fuel = label(319, 192, '-- L/TUR', small, '#aab8c8', 'center')
        # Engine health sits on the engine cover, behind the cockpit.
        self.engine = label(146, 144, '', small, '#ffffff', 'center')
        # Remove the header band without shrinking the car or its labels.
        for item in cv.find_all():
            if item != background:
                cv.move(item, 0, -32)
        self.tire_life = [(item, left, top-32, right, bottom-32)
                          for item, left, top, right, bottom in self.tire_life]
        self.close_item = label(347, 10, '\u00d7', normal, '#cbd5e1', 'center')
        cv.itemconfigure(self.close_item, tags='close', state='hidden')
        cv.scale('all', 0, 0, s, s)
        cv.bind('<Enter>', lambda event: cv.itemconfigure('close', state='normal' if not self.managed and not self.locked else 'hidden'))
        cv.bind('<Leave>', lambda event: cv.itemconfigure('close', state='hidden'))
        cv.tag_bind('close', '<ButtonPress-1>', self.click_close)
        cv.bind('<ButtonPress-1>', self.drag_start)
        cv.bind('<B1-Motion>', self.drag_move)
        cv.bind('<ButtonRelease-1>', self.drag_end)
        if not self.managed:
            cv.bind('<Button-3>', self.right_click_close)
        root.protocol('WM_DELETE_WINDOW', self.close)
        self.user = c.WinDLL('user32', use_last_error=True)
        self.user.GetAncestor.argtypes = [w.HWND, w.UINT]
        self.user.GetAncestor.restype = w.HWND
        self.user.GetWindowLongW.argtypes = [w.HWND, c.c_int]
        self.user.GetWindowLongW.restype = w.LONG
        self.user.SetWindowLongW.argtypes = [w.HWND, c.c_int, w.LONG]
        self.user.SetWindowPos.argtypes = [w.HWND, w.HWND, c.c_int, c.c_int, c.c_int, c.c_int, w.UINT]
        root.withdraw()
        self.auto_hidden = True
        root.update_idletasks()
        self.hwnd = self.user.GetAncestor(root.winfo_id(), 2)
        style = self.user.GetWindowLongW(self.hwnd, -20)
        self.window_style = (style | 0x08000080) & ~0x00040000
        self.apply_lock_style()
        self.foreground = GameForeground()
        self.feed = TelemetryFeed(RFactorVehicleStatus(), active_period=.2)
        self.tick()

    def default_position(self):
        self._monitor_rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
        return panel_position('vehicle_status', self.root.winfo_screenwidth(), self.root.winfo_screenheight(),
                              self.width, self.height, monitor_rect=self._monitor_rect)

    def show(self):
        self.root.geometry(self.default_position())
        self.raise_at = 0

    def drag_end(self, event):
        if self.closed or not self.root.winfo_exists() or not hasattr(self, 'drag'):
            return
        position = getattr(self, 'drag_position', (self.root.winfo_x(), self.root.winfo_y()))
        origin = getattr(self, 'drag_origin', position)
        del self.drag
        if not self.locked and position != origin:
            save_panel_position('vehicle_status', *position, self.root.winfo_screenwidth(), self.root.winfo_screenheight(), self.width)

    def render(self, frame):
        damage = frame.get('damage') if frame else None
        for index, (item, healthy) in self.damage_parts.items():
            state = damage.get(index) if damage else None
            color = '#ed0026' if state == 2 else '#ffe310' if state == 1 else healthy
            self.configure_item(item, fill=color)
        for index, (values, brake) in enumerate(self.wheel_items):
            wheel = frame['wheels'][index] if frame else dict(temperatures=(None,)*3, brake=None)
            average = average_tyre_temperature(wheel['temperatures'])
            self.configure_item(values[0], text=temperature_text(average)+'\u00b0C')
            color = thermal_color(average)
            # A dimmer copy of the same heat colour keeps white digits legible.
            tint = '#'+''.join(f'{round(int(color[j:j+2], 16)*.32):02x}' for j in (1, 3, 5))
            self.configure_item(self.temperature_cells[index][0], fill=tint)
            self.configure_item(brake, text='FREN '+temperature_text(wheel['brake'])+'\u00b0')
            bar, left, top, right, bottom = self.tire_life[index]
            failed = wheel.get('flat') or wheel.get('detached')
            self.configure_item(self.tire_frames[index], outline='#ed0026' if failed else '#67798a')
            self.configure_item(bar, fill='#ed0026' if failed else '#20e878')
            remaining = wheel.get('remaining')
            self.configure_item(bar, state='hidden' if remaining is None else 'normal')
            # Remaining life in percent: dark digits on the bar while it fills
            # at least half the tyre, otherwise white in the empty part above.
            text = self.tire_text[index]
            covered = remaining is not None and remaining >= .5
            self.configure_item(text, text='' if remaining is None else str(round(remaining*100)),
                                fill='#0a1017' if covered else '#ffffff')
            if remaining is not None:
                level = bottom-(bottom-top)*remaining
                middle = (level+bottom)/2 if covered else (top+level)/2
                for item, coords in ((bar, (left, level, right, bottom)), (text, ((left+right)/2, middle))):
                    coords = tuple(v*self.scale for v in coords)
                    if self.life_coords.get(item) != coords:
                        self.canvas.coords(item, *coords)
                        self.life_coords[item] = coords

        for key, item in (('water', self.water), ('oil', self.oil)):
            self.configure_item(item, text=temperature_text(frame[key] if frame else None)+'\u00b0C')
        fuel = frame['fuel'] if frame else None
        self.configure_item(self.fuel, text='-- L' if fuel is None else f'{fuel:.1f} L')
        laps = frame.get('fuel_laps') if frame else None
        self.configure_item(self.fuel_laps, text='-- TUR' if laps is None else f'{laps} TUR')
        per_lap = frame.get('fuel_per_lap') if frame else None
        self.configure_item(self.lap_fuel, text='-- L/TUR' if per_lap is None else f'{per_lap:.2f} L/TUR')
        health = frame.get('engine_health') if frame else None
        self.configure_item(self.engine, text='' if health is None else f'%{round(health*100)}',
                            fill='#ffffff' if health is None or health >= .3 else '#ffe310' if health >= .1 else '#ed0026')


    def tick(self):
        if self.closed:
            return
        started = time.monotonic()
        interval = 200
        try:
            _, frame, in_car, _, received = self.feed.sample()
            active = self.foreground.is_game_active()
            self.feed.set_background(not active)
            visible = in_car and active
            if not visible and not self.auto_hidden:
                self.root.withdraw()
                self.auto_hidden = True
                self.last_frame = None
            elif visible and self.auto_hidden:
                if not has_saved_position('vehicle_status'):
                    rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
                    if rect != self._monitor_rect:
                        self._monitor_rect = rect
                        self.root.geometry(f'{self.width}x{self.height}{self.default_position()}')
                self.root.deiconify()
                self.auto_hidden = False
            if visible:
                if started >= self.raise_at:
                    self.user.SetWindowPos(self.hwnd, w.HWND(-1), 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002)
                    self.raise_at = started+.5
                if frame is not None and started-received <= .6:
                    self.last_frame, self.last_frame_at = frame, received
                last_frame = getattr(self, 'last_frame', None)
                last_at = getattr(self, 'last_frame_at', 0.0)
                self.render(last_frame if started-last_at <= .6 else None)
        except Exception as exc:
            log_overlay_error('vehicle_status', exc)
        finally:
            if not self.closed:
                try:
                    self.update_id = self.root.after(max(1, interval-round((time.monotonic()-started)*1000)), self.tick)
                except tk.TclError:
                    self.closed = True

    def close(self):
        if self.closed:
            return
        self.closed = True
        if self.update_id:
            self.root.after_cancel(self.update_id)
        if self.feed:
            self.feed.close()
        self.root.destroy()
