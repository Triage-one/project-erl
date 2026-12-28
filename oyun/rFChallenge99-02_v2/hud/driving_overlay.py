"""Compact gear, speed and rev-limit-relative lights from measured telemetry."""
import ctypes as c
from ctypes import wintypes as w
import time

from desktop_ui import tk
from delta_overlay import DeltaOverlay
from delta_runtime import TelemetryFeed, log_overlay_error
from game_visibility import GameForeground
from hud_geometry import HUD_BACKGROUND, rounded_points
from hud_layout import active_monitor_rect, has_saved_position, panel_position, save_panel_position
from driving_hud_data import RFactorDrivingHUD, display_driving, display_laps
from standings_data import lap_text


LED_OFF, LED_RING = '#263442', '#586a7c'


def led_image(diameter, fill, ring=LED_RING, ring_width=1.0, background=HUD_BACKGROUND, samples=4):
    """Anti-aliased LED: Tk canvas ovals have jagged edges once scaled up.
    Whole-pixel diameter and ring keep the edge on pixel boundaries (sharp)."""
    size = diameter
    centre, radius = size/2, diameter/2
    colours = [tuple(int(c[i:i+2], 16) for i in (1, 3, 5)) for c in (background, ring, fill)]
    rows = []
    for y in range(size):
        row = []
        for x in range(size):
            total = [0, 0, 0]
            for sy in range(samples):
                for sx in range(samples):
                    dx = x+(sx+.5)/samples-centre
                    dy = y+(sy+.5)/samples-centre
                    distance = (dx*dx+dy*dy)**.5
                    colour = colours[0 if distance > radius else 1 if distance > radius-ring_width else 2]
                    for i in range(3):
                        total[i] += colour[i]
            row.append('#%02x%02x%02x' % tuple(round(v/samples**2) for v in total))
        rows.append('{'+' '.join(row)+'}')
    image = tk.PhotoImage(width=size, height=size)
    image.put(' '.join(rows))
    return image


class DrivingOverlay:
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
        self._monitor_rect = active_monitor_rect(root.winfo_screenwidth(), root.winfo_screenheight())
        # About 25% larger than the original 160 px (1920 wide) panel.
        self.width = min(240, max(180, round(self._monitor_rect[2]/9.6)))
        self.scale = s = self.width/160
        self.height = round(120*s)
        self.last_frame = None
        self.last_frame_at = 0
        root.title('Vites ve hiz HUD')
        root.overrideredirect(True)
        root.attributes('-topmost', True)
        root.attributes('-transparentcolor', '#010203')
        root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        self.canvas = cv = tk.Canvas(root, width=self.width, height=self.height, bg='#010203', highlightthickness=0)
        cv.pack()
        cv.create_polygon(*rounded_points(0, 0, 160, 120, 7), fill=HUD_BACKGROUND, outline='')
        # Built once per colour; rendering only swaps the image.
        # Lit LEDs are a solid dot: a grey ring around a bright colour reads as blur.
        self.led_images = {colour: led_image(round(9*s), colour, ring=LED_RING if colour == LED_OFF else colour)
                           for colour in (LED_OFF, '#20e878', '#e6b52a', '#ed0026')}
        self.lights = [cv.create_image(15+i*14.5, 12.5, image=self.led_images[LED_OFF]) for i in range(10)]
        self.gear = cv.create_text(80, 38, text='--', fill='#ffffff', font=('Verdana', -round(29*s), 'bold'))
        self.speed = cv.create_text(80, 63, text='--', fill='#ffffff', font=('Verdana', -round(16*s), 'bold'))
        cv.create_text(80, 76, text='km/h', fill='#8999ab', font=('Verdana', -round(8*s), 'bold'))
        cv.create_line(10, 85, 150, 85, fill='#3a4a5c')
        lap_font = ('Verdana', -round(11*s), 'bold')  # labels and times share one size
        cv.create_text(12, 96, text='TUR', anchor='w', fill='#8999ab', font=lap_font)
        cv.create_text(12, 110, text='EN İYİ', anchor='w', fill='#8999ab', font=lap_font)
        self.current_lap = cv.create_text(148, 96, text=lap_text(None), anchor='e', fill='#ffffff', font=lap_font)
        self.best_lap = cv.create_text(148, 110, text=lap_text(None), anchor='e', fill='#b78cff', font=lap_font)
        cv.create_text(149, 31, text='\u00d7', fill='#cbd5e1', font=('Verdana', -round(12*s)), tags='close', state='hidden')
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
        self.feed = TelemetryFeed(RFactorDrivingHUD(), active_period=1/60)
        self.tick()

    def default_position(self):
        self._monitor_rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
        return panel_position('driving', self.root.winfo_screenwidth(), self.root.winfo_screenheight(),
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
            save_panel_position('driving', *position, self.root.winfo_screenwidth(), self.root.winfo_screenheight(), self.width)

    def render(self, frame):
        gear, speed, lights = display_driving(frame)
        self.configure_item(self.gear, text=gear)
        self.configure_item(self.speed, text=speed)
        current, best = display_laps(frame)
        self.configure_item(self.current_lap, text=lap_text(current))
        self.configure_item(self.best_lap, text=lap_text(best))
        for index, item in enumerate(self.lights):
            color = '#20e878' if index < 6 else '#e6b52a' if index < 8 else '#ed0026'
            self.configure_item(item, image=self.led_images[color if index < lights else LED_OFF])

    def tick(self):
        if self.closed:
            return
        started = time.monotonic()
        interval = 100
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
                if not has_saved_position('driving'):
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
                if frame is not None and started-received <= .4:
                    self.last_frame, self.last_frame_at = frame, received
                self.render(self.last_frame if started-self.last_frame_at <= .4 else None)
            interval = 16 if visible else 100
        except Exception as exc:
            log_overlay_error('driving', exc)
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
