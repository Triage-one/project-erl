"""Draggable rFactor lap delta HUD; uses read-only shared memory."""
import ctypes as c
from ctypes import wintypes as w
import math
import time

# Initialize the same DPI/Tk environment as the existing HUD.
from desktop_ui import tk
from tkinter.font import Font
from lap_delta import LapDelta
from rfactor_telemetry import RFactorDeltaTelemetry
from delta_runtime import TelemetryFeed, DeltaSmoother, debug_log, log_overlay_error
from delta_engine import DeltaEngine
from game_visibility import GameForeground
from hud_geometry import rounded_points, HUD_BACKGROUND
from hud_layout import active_monitor_rect, has_saved_position, panel_position, save_panel_position

_MODEL_RESULT = object()


def delta_palette(delta, rate=0.0):
    """Return (bar_color, text_color, cursor_color) from live delta sign and rate of change.

    - Ahead (delta < 0) & gaining (rate <= +0.02): Bright Green
    - Ahead (delta < 0) & losing  (rate >  +0.02): Yellow-Green
    - Behind (delta > 0) & gaining (rate < -0.02): Orange-Amber (actively gaining!)
    - Behind (delta > 0) & losing  (rate >= -0.02): Deep Red
    """
    if delta is None or not math.isfinite(delta) or delta == 0:
        return '#15985c', '#ffffff', '#f2c5cf'
    if delta < 0:
        if rate <= 0.02:
            return '#15985c', '#20e878', '#b5f4d0'
        return '#65a30d', '#a3e635', '#d9f99d'
    if rate < -0.02:
        return '#ea580c', '#fb923c', '#fed7aa'
    return '#bd1837', '#ed0026', '#f2c5cf'


class DeltaRateTracker:
    """Smooth rate of change of delta (seconds/second) over ~0.30s."""
    TAU = 0.30

    def __init__(self):
        self.reset()

    def reset(self):
        self.rate = 0.0
        self.last_delta = None
        self.last_time = None
        self.key = None

    def update(self, delta, now, key):
        if key != self.key:
            self.reset()
            self.key = key
        if delta is None or not math.isfinite(delta):
            self.rate = 0.0
            self.last_delta = None
            self.last_time = None
            return 0.0
        if self.last_delta is None or self.last_time is None:
            self.last_delta = delta
            self.last_time = now
            self.rate = 0.0
            return 0.0
        dt = now - self.last_time
        if dt <= 0.0:
            return self.rate
        if dt > 1.0:
            self.rate = 0.0
            self.last_delta = delta
            self.last_time = now
            return 0.0
        instant = max(-5.0, min(5.0, (delta - self.last_delta) / dt))
        alpha = -math.expm1(-dt / self.TAU)
        self.rate += alpha * (instant - self.rate)
        self.last_delta = delta
        self.last_time = now
        return self.rate


def clip_bar(points, left, right):
    """Intersect a rounded bar polygon with a vertical fill/cursor interval."""
    vertices = list(zip(points[::2], points[1::2]))
    for bound, direction in ((left, 1), (right, -1)):
        result = []
        if not vertices:
            break
        previous = vertices[-1]
        for current in vertices:
            before = (previous[0]-bound)*direction >= 0
            inside = (current[0]-bound)*direction >= 0
            if before != inside:
                t = (bound-previous[0])/(current[0]-previous[0])
                result.append((bound, previous[1]+t*(current[1]-previous[1])))
            if inside:
                result.append(current)
            previous = current
        vertices = result
    return [coordinate for vertex in vertices for coordinate in vertex]


class DeltaOverlay:
    WIDTH = 640
    HEIGHT = 78
    BAR_RANGE = 2.0
    RED = '#ed0026'
    GREEN = '#20e878'
    AMBER = '#f59e0b'
    MUTED = '#94a3b8'
    INK = HUD_BACKGROUND

    def __init__(self, root, managed=False, locked=False):
        self.root = root
        self.managed = bool(managed)
        self.locked = bool(locked)
        self.telemetry = RFactorDeltaTelemetry()
        self.model = LapDelta(log=debug_log.log)
        self.engine = DeltaEngine(self.model, log=debug_log.log)
        self.smoother = DeltaSmoother()
        self.rate_tracker = DeltaRateTracker()
        self.feed = None
        self.style_cache = {}
        self.position_cache = {}
        self.last_sector_result = object()
        self.shown_number = None
        self.last_bar_end = None
        self.last_bar_filled = False
        self.closed = False
        self.auto_hidden = False
        self.game_active = False
        self.update_id = None
        self.raise_at = 0
        self._monitor_rect = active_monitor_rect(root.winfo_screenwidth(), root.winfo_screenheight())
        self.width = min(780, max(350, round(self._monitor_rect[2]*.35)))
        self.scale = self.width/self.WIDTH
        self.height = round(self.HEIGHT*self.scale)
        self.user = c.WinDLL('user32', use_last_error=True)
        self.foreground = GameForeground()
        self.user.GetAncestor.argtypes = [w.HWND, w.UINT]
        self.user.GetAncestor.restype = w.HWND
        self.user.GetWindowLongW.argtypes = [w.HWND, c.c_int]
        self.user.GetWindowLongW.restype = w.LONG
        self.user.SetWindowLongW.argtypes = [w.HWND, c.c_int, w.LONG]
        self.user.SetWindowPos.argtypes = [w.HWND, w.HWND, c.c_int, c.c_int, c.c_int, c.c_int, w.UINT]
        root.title('Delta HUD')
        root.overrideredirect(True)
        root.attributes('-topmost', True)
        root.attributes('-transparentcolor', '#010203')
        root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        self.canvas = cv = tk.Canvas(root, width=self.width, height=self.height, bg='#010203', highlightthickness=0)
        cv.pack()
        self.split_font = Font(root, family='Verdana', size=-round(14*self.scale), weight='bold')
        self.sector_box = self.rounded_box(222, 8, 418, 28, 6)
        self.sector_number = cv.create_text(229, 18, text='1:', anchor='w', fill='#e6b52a', font=self.split_font)
        self.sector_time = cv.create_text(253, 18, text='--.---', anchor='w', fill='#ffffff', font=self.split_font)
        self.sector_diff = cv.create_text(347, 18, text='--', anchor='w', fill='#cbd5e1', font=self.split_font)
        self.rounded_box(28, 31, 612, 49, 6)
        self.inner_bar_points = tuple(value*self.scale for value in rounded_points(29, 32, 611, 48, 5))
        self.bar = cv.create_polygon(320, 32, 320, 48, 320, 48, fill=self.GREEN, outline='', state='hidden')
        cv.create_line(320, 32, 320, 48, fill='#536170')
        self.cursor = cv.create_polygon(318, 32, 322, 32, 322, 48, 318, 48, fill='#f2c5cf', outline='')
        self.rounded_box(280, 52, 360, 74, 6)
        self.value_font = Font(root, family='Verdana', size=-round(17*self.scale), weight='bold')
        self.value = cv.create_text(320, 63, text='--.--', fill=self.MUTED, font=self.value_font)
        self._last_value_text = None
        cv.create_text(622, 20, text='×', fill='#e2e8f0', font=('Segoe UI', -round(17*self.scale)), tags='close', state='hidden')
        cv.scale('all', 0, 0, self.scale, self.scale)
        cv.bind('<Enter>', lambda event: cv.itemconfigure('close', state='normal' if not self.managed and not self.locked else 'hidden'))
        cv.bind('<Leave>', lambda event: cv.itemconfigure('close', state='hidden'))
        cv.tag_bind('close', '<ButtonPress-1>', self.click_close)
        cv.bind('<ButtonPress-1>', self.drag_start)
        cv.bind('<B1-Motion>', self.drag_move)
        cv.bind('<ButtonRelease-1>', self.drag_end)
        if not self.managed:
            cv.bind('<Button-3>', self.right_click_close)
        root.protocol('WM_DELETE_WINDOW', self.close)
        root.withdraw()
        self.auto_hidden = True
        root.update_idletasks()
        self.hwnd = self.user.GetAncestor(root.winfo_id(), 2)
        style = self.user.GetWindowLongW(self.hwnd, -20)
        # No activation, taskbar button, or Alt-Tab entry for the HUD itself.
        self.window_style = (style | 0x08000080) & ~0x00040000
        self.apply_lock_style()
        debug_log.log('startup: DeltaOverlay ready')
        self.feed = TelemetryFeed(self.telemetry, on_sample=self.engine.update, on_error=self.engine.log_feed_error)
        self.tick()

    def rounded_box(self, x1, y1, x2, y2, radius):
        return self.canvas.create_polygon(*rounded_points(x1, y1, x2, y2, radius), fill=self.INK, outline='')

    def configure_item(self, item, **options):
        cached = self.style_cache.setdefault(item, {})
        changed = {key: value for key, value in options.items() if cached.get(key) != value}
        if changed:
            self.canvas.itemconfigure(item, **changed)
            cached.update(changed)

    def position_item(self, item, *coords):
        if self.position_cache.get(item) != coords:
            self.canvas.coords(item, *coords)
            self.position_cache[item] = coords

    def apply_lock_style(self):
        if not getattr(self, 'hwnd', None):
            return
        desired = self.window_style | 0x20 if self.locked else self.window_style & ~0x20
        self.window_style = desired
        self.user.SetWindowLongW(self.hwnd, -20, desired)

    def set_locked(self, locked):
        self.locked = bool(locked)
        self.apply_lock_style()

    def right_click_close(self, event=None):
        if not self.managed and not self.locked:
            self.close()

    def click_close(self, event):
        if not self.managed and not self.locked:
            self.close()
        return 'break'

    def drag_start(self, event):
        if self.closed or self.locked or not self.root.winfo_exists():
            return
        if 'close' in self.canvas.gettags('current'):
            return
        self.drag_origin = (self.root.winfo_x(), self.root.winfo_y())
        self.drag_position = self.drag_origin
        self.drag = (event.x_root-self.root.winfo_x(), event.y_root-self.root.winfo_y())

    def drag_move(self, event):
        if self.closed or self.locked or not self.root.winfo_exists() or not hasattr(self, 'drag'):
            return
        self.drag_position = (event.x_root-self.drag[0], event.y_root-self.drag[1])
        self.root.geometry(f'{self.drag_position[0]:+d}{self.drag_position[1]:+d}')

    def drag_end(self, event):
        if self.closed or not self.root.winfo_exists() or not hasattr(self, 'drag'):
            return
        position = getattr(self, 'drag_position', (self.root.winfo_x(), self.root.winfo_y()))
        origin = getattr(self, 'drag_origin', position)
        del self.drag
        if not self.locked and position != origin:
            save_panel_position('delta', *position, self.root.winfo_screenwidth(), self.root.winfo_screenheight(), self.width)

    def show(self):
        self.root.geometry(self.default_position())
        self.raise_at = 0

    def default_position(self):
        self._monitor_rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
        return panel_position('delta', self.root.winfo_screenwidth(), self.root.winfo_screenheight(),
                              self.width, self.height, monitor_rect=self._monitor_rect)

    def reset_reference(self):
        self.engine.reset()
        self.smoother.reset()
        self.rate_tracker.reset()
        self.last_bar_end = None
        self.last_bar_filled = False

    def tick(self):
        if self.closed:
            return
        started = time.monotonic()
        interval = 100
        try:
            _, frame, in_car, _, received = self.feed.sample()
            game_active = self.foreground.is_game_active()
            self.game_active = game_active
            self.feed.set_background(not game_active)
            state = self.engine.snapshot()
            visible = in_car and game_active
            if not visible and not self.auto_hidden:
                self.root.withdraw()
                self.auto_hidden = True
                self.smoother.reset()
                self.rate_tracker.reset()
                self.last_bar_end = None
                self.last_bar_filled = False
            elif visible and self.auto_hidden:
                if not has_saved_position('delta'):
                    rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
                    if rect != self._monitor_rect:
                        self._monitor_rect = rect
                        self.root.geometry(f'{self.width}x{self.height}{self.default_position()}')
                self.root.deiconify()
                self.auto_hidden = False
                self.last_bar_end = None
                self.last_bar_filled = False
            now = time.monotonic()
            if not self.auto_hidden and now >= self.raise_at:
                self.user.SetWindowPos(self.hwnd, w.HWND(-1), 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002)
                self.raise_at = now+.5
            if visible:
                target = state.delta if frame is not None and started-received <= .25 else None
                key = (state.context, state.reference_version, state.lap, state.start)
                if not state.has_reference:
                    self.smoother.reset()
                    self.rate_tracker.reset()
                    delta = None
                    rate = 0.0
                else:
                    delta = self.smoother.update(target, started, key)
                    rate = self.rate_tracker.update(delta, started, key)
                self.render(delta, frame, state.sector_result,
                            reference_version=state.reference_version,
                            collecting=state.collecting, rate=rate,
                            has_reference=state.has_reference)
            interval = 100 if self.auto_hidden else 16
        except Exception as exc:
            log_overlay_error('delta', exc)
        finally:
            if not self.closed:
                try:
                    self.update_id = self.root.after(max(1, interval-round((time.monotonic()-started)*1000)), self.tick)
                except tk.TclError:
                    self.closed = True

    def _fit_value_font(self, text):
        if text == self._last_value_text:
            return
        self._last_value_text = text
        size = -round(17*self.scale)
        min_size = -round(11*self.scale)
        max_width = 74*self.scale
        self.value_font.configure(size=size)
        while self.value_font.measure(text) > max_width and size < min_size:
            size += 1
            self.value_font.configure(size=size)

    def render(self, delta, frame, sector_result=_MODEL_RESULT, reference_version=None, collecting=False, rate=0.0, has_reference=None):
        if reference_version is None:
            reference_version = self.model.reference_version
        if has_reference is None:
            has_reference = bool(self.model.reference) if reference_version > 0 else False

        if not has_reference:
            self.shown_number = None
            label = 'KAYIT' if collecting else '--.--'
            text_color = self.AMBER if collecting else self.MUTED
            bar_color = '#15985c'
            cursor_color = self.AMBER if collecting else self.MUTED
            self._fit_value_font(label)
            self.configure_item(self.value, text=label, fill=text_color)
            delta = None
        elif delta is None:
            self.shown_number = None
            bar_color = '#15985c'
            cursor_color = self.MUTED
            self._fit_value_font('--.--')
            self.configure_item(self.value, text='--.--', fill=self.MUTED)
        else:
            if self.shown_number is None or abs(delta-self.shown_number) >= .007:
                self.shown_number = round(delta, 2)
            shown = self.shown_number
            bar_color, text_color, cursor_color = delta_palette(delta, rate)
            if shown == 0:
                self._fit_value_font('0.00')
                self.configure_item(self.value, text='0.00', fill='#ffffff')
            else:
                # Keep text color aligned with displayed sign around zero.
                _, shown_text_color, _ = delta_palette(shown, rate)
                value_text = f'{shown:+.2f}'
                self._fit_value_font(value_text)
                self.configure_item(self.value, text=value_text, fill=shown_text_color)

        end = round((320 if delta is None else 320+max(-1, min(1, delta/self.BAR_RANGE))*291)*self.scale)
        center = 320*self.scale
        filled = delta is not None and abs(end-center) >= 1
        if end != self.last_bar_end or filled != self.last_bar_filled:
            if filled:
                points = clip_bar(self.inner_bar_points, min(center, end), max(center, end))
                if len(points) >= 6:
                    self.position_item(self.bar, *points)
                else:
                    filled = False
            points = clip_bar(self.inner_bar_points, end-2*self.scale, end+2*self.scale)
            if len(points) >= 6:
                self.position_item(self.cursor, *points)
            self.last_bar_end = end
            self.last_bar_filled = filled
        self.configure_item(self.bar, state='normal' if filled else 'hidden', fill=bar_color)
        self.configure_item(self.cursor, fill=cursor_color)

        result = self.model.sector_result if sector_result is _MODEL_RESULT else sector_result
        if result == self.last_sector_result:
            return
        self.last_sector_result = result
        for item in (self.sector_box, self.sector_number, self.sector_time, self.sector_diff):
            self.configure_item(item, state='normal' if result else 'hidden')
        if not result:
            return
        number, duration, difference = result
        millis = round(duration*1000)
        clock = f'{millis//1000}.{millis%1000:03d}' if millis < 60000 else f'{millis//60000}:{millis//1000%60:02d}.{millis%1000:03d}'
        diff = '--' if difference is None else f'{0.0 if abs(difference) < .005 else difference:+.2f}'
        sector_color = '#cbd5e1' if difference is None else self.GREEN if difference < -.005 else self.RED if difference >= .005 else '#ffffff'
        self.configure_item(self.sector_number, text=f'{number}:')
        self.configure_item(self.sector_time, text=clock)
        self.configure_item(self.sector_diff, text=diff, fill=sector_color)
        texts = (f'{number}:', clock, diff)
        # Keep a compact centered row as the number of digits changes.
        size = -round(14*self.scale)
        self.split_font.configure(size=size)
        while sum(self.split_font.measure(t) for t in texts)+12*self.scale > 178*self.scale and size < -round(10*self.scale):
            size += 1
            self.split_font.configure(size=size)
        widths = [self.split_font.measure(t) for t in texts]
        x = self.width/2-(sum(widths)+12*self.scale)/2
        for item, width in zip((self.sector_number, self.sector_time, self.sector_diff), widths):
            self.position_item(item, x, 18*self.scale)
            x += width+6*self.scale

    def close(self):
        if self.closed:
            return
        self.closed = True
        if self.update_id:
            self.root.after_cancel(self.update_id)
        if self.feed:
            self.feed.close()
        self.engine.close()
        self.root.destroy()
