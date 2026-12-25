"""Read-only pedal HUD: rFactor telemetry by default; --device for XInput."""
import ctypes as c
from ctypes import wintypes as w
import sys
import time

from desktop_ui import tk
from rfactor_telemetry import RFactorPedals
from delta_runtime import TelemetryFeed, log_overlay_error
from game_visibility import GameForeground
from hud_geometry import rounded_points, HUD_BACKGROUND
from hud_layout import active_monitor_rect, has_saved_position, panel_position, save_panel_position
from pedal_runtime import PedalSource, PedalHistory, graph_points


class PedalOverlay:
    WIDTH, HEIGHT = 260, 100

    def __init__(self, root, source='rfactor', managed=False, locked=False):
        self.root, self.source = root, source
        self.managed = bool(managed)
        self.telemetry = RFactorPedals() if source == 'rfactor' else None
        self.input = PedalSource(self.telemetry)
        self.history = PedalHistory()
        self.foreground = GameForeground()
        self.feed = None
        self.auto_hidden = False
        self.game_active = False
        self.update_id = None
        self.locked = bool(locked)
        self.closed = False
        self.raise_at = self.hover_at = 0
        self.hovered = None
        self.style_cache, self.position_cache = {}, {}
        self.last_history_version = None
        self.trace_items = {1: [], 2: []}
        self._monitor_rect = active_monitor_rect(root.winfo_screenwidth(), root.winfo_screenheight())
        self.width = min(340, max(190, round(self._monitor_rect[2]*.1354)))
        self.scale = s = self.width/self.WIDTH
        self.height = round(self.HEIGHT*s)
        self.user = c.WinDLL('user32', use_last_error=True)
        self.user.GetAncestor.argtypes = [w.HWND, w.UINT]
        self.user.GetAncestor.restype = w.HWND
        self.user.GetWindowLongW.argtypes = [w.HWND, c.c_int]
        self.user.GetWindowLongW.restype = w.LONG
        self.user.SetWindowLongW.argtypes = [w.HWND, c.c_int, w.LONG]
        self.user.SetWindowPos.argtypes = [w.HWND, w.HWND, c.c_int, c.c_int, c.c_int, c.c_int, w.UINT]
        self.user.GetCursorPos.argtypes = [c.POINTER(w.POINT)]
        self.user.GetWindowRect.argtypes = [w.HWND, c.POINTER(w.RECT)]
        self.kernel = c.WinDLL('kernel32', use_last_error=True)
        self.kernel.CreateEventW.argtypes = [c.c_void_p, w.BOOL, w.BOOL, w.LPCWSTR]
        self.kernel.CreateEventW.restype = w.HANDLE
        self.kernel.WaitForSingleObject.argtypes = [w.HANDLE, w.DWORD]
        self.kernel.CloseHandle.argtypes = [w.HANDLE]
        self.show_event = self.kernel.CreateEventW(None, False, False, 'Local\\RFactorPedalHUDShow')
        root.title('Pedal HUD')
        root.overrideredirect(True)
        root.attributes('-topmost', True)
        root.attributes('-transparentcolor', '#010203')
        root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        self.canvas = cv = tk.Canvas(root, width=self.width, height=self.height, bg='#010203', highlightthickness=0)
        cv.pack()
        cv.create_polygon(*rounded_points(3, 3, 257, 97, 8), fill=HUD_BACKGROUND, outline='')
        for y in (12, 30.5, 49, 67.5, 86):
            cv.create_line(12, y, 248, y, fill='#2a343e', width=1)
        self.labels = [cv.create_text(14, 93, text='', anchor='w', fill='#ff606d', font=('Segoe UI', -round(10*s), 'bold'), state='hidden'),
                       cv.create_text(246, 93, text='', anchor='e', fill='#80ee66', font=('Segoe UI', -round(10*s), 'bold'), state='hidden')]
        self.close_text = cv.create_text(247, 13, text='\u00d7', fill='#cbd5e1', font=('Verdana', -round(13*s)), state='hidden', tags='close')
        cv.scale('all', 0, 0, s, s)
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
        self.window_style = (self.user.GetWindowLongW(self.hwnd, -20) | 0x08000080) & ~0x00040000
        self.apply_lock_style()
        self.feed = TelemetryFeed(self.input, on_sample=self.history.add)
        self.tick()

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
        if not getattr(self, 'closed', False) and getattr(self, 'hwnd', None):
            try:
                self.update_hover()
            except Exception:
                pass

    def right_click_close(self, event=None):
        if not self.managed and not self.locked:
            self.close()

    def drag_start(self, event):
        if self.closed or self.locked or not self.root.winfo_exists():
            return
        if 'close' in self.canvas.gettags('current'):
            return
        self.drag_origin = (self.root.winfo_x(), self.root.winfo_y())
        self.drag_position = self.drag_origin
        self.drag = (event.x_root-self.root.winfo_x(), event.y_root-self.root.winfo_y())

    def drag_move(self, event):
        if self.closed or not self.root.winfo_exists() or not hasattr(self, 'drag'):
            return
        if not self.locked:
            self.drag_position = (event.x_root-self.drag[0], event.y_root-self.drag[1])
            self.root.geometry(f'{self.drag_position[0]:+d}{self.drag_position[1]:+d}')

    def drag_end(self, event):
        if self.closed or not self.root.winfo_exists() or not hasattr(self, 'drag'):
            return
        position = getattr(self, 'drag_position', (self.root.winfo_x(), self.root.winfo_y()))
        origin = getattr(self, 'drag_origin', position)
        del self.drag
        if not self.locked and position != origin:
            save_panel_position('pedal', *position, self.root.winfo_screenwidth(), self.root.winfo_screenheight(), self.width)

    def click_close(self, event):
        if not self.managed and not self.locked:
            self.close()
        return 'break'

    def show(self):
        self.root.geometry(self.default_position())
        self.raise_at = 0

    def default_position(self):
        self._monitor_rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
        return panel_position('pedal', self.root.winfo_screenwidth(), self.root.winfo_screenheight(),
                              self.width, self.height, monitor_rect=self._monitor_rect)

    def set_driving_visibility(self, visible):
        if not visible and not self.auto_hidden:
            self.auto_hidden = True
            self.root.withdraw()
        elif visible and self.auto_hidden:
            if not has_saved_position('pedal'):
                rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
                if rect != self._monitor_rect:
                    self._monitor_rect = rect
                    self.root.geometry(f'{self.width}x{self.height}{self.default_position()}')
            self.auto_hidden = False
            self.root.deiconify()
            self.raise_at = 0
            self.hover_at = 0

    def update_hover(self):
        point, rect = w.POINT(), w.RECT()
        self.user.GetCursorPos(c.byref(point))
        self.user.GetWindowRect(self.hwnd, c.byref(rect))
        inside = rect.left <= point.x < rect.right and rect.top <= point.y < rect.bottom
        show_close = inside and not self.managed and not self.locked
        self.configure_item(self.close_text, state='normal' if show_close else 'hidden')
        for item in self.labels:
            self.configure_item(item, state='normal' if inside and not self.locked else 'hidden')
        desired = self.window_style | 0x20 if self.locked else self.window_style & ~0x20
        if desired != self.window_style:
            self.user.SetWindowLongW(self.hwnd, -20, desired)
            self.window_style = desired
        self.hovered = inside

    def toggle_lock(self):
        self.set_locked(not self.locked)

    def render(self, values):
        for channel, item in enumerate(self.labels):
            text = ('FREN' if channel == 0 else 'GAZ')+' '+('--' if values is None else f'{round(values[channel]*100)}%')
            self.configure_item(item, text=text)
        version, samples = self.history.snapshot()
        if version == self.last_history_version:
            return
        self.last_history_version = version
        created = False
        s = self.scale
        shadow_width = max(1, round(4*s))
        line_width = max(1, round(2*s))
        for channel, color, shadow_color in ((1, '#ff606d', '#3c1b22'), (2, '#80ee66', '#24412b')):
            groups = graph_points(samples, channel, left=12*s, right=248*s, top=12*s, bottom=86*s)
            pool = self.trace_items[channel]
            while len(pool) < len(groups):
                created = True
                shadow = self.canvas.create_line(0, 0, 1, 0, fill=shadow_color, width=shadow_width, capstyle='round', joinstyle='round')
                line = self.canvas.create_line(0, 0, 1, 0, fill=color, width=line_width, capstyle='round', joinstyle='round')
                pool.append((shadow, line))
            for i, pair in enumerate(pool):
                for item in pair:
                    self.configure_item(item, state='normal' if i < len(groups) else 'hidden')
                    if i < len(groups):
                        self.position_item(item, *groups[i])
            # A burst of missing snapshots must not leave hundreds of dormant
            # canvas items behind for the rest of the session.
            while len(pool) > len(groups)+4:
                for item in pool.pop():
                    self.canvas.delete(item)
                    self.style_cache.pop(item, None)
                    self.position_cache.pop(item, None)
        if created:
            self.canvas.tag_raise('close')
            for item in self.labels:
                self.canvas.tag_raise(item)

    def tick(self):
        if self.closed:
            return
        started = time.monotonic()
        interval = 100
        try:
            if self.show_event and self.kernel.WaitForSingleObject(self.show_event, 0) == 0:
                self.show()
            self.game_active = self.foreground.is_game_active()
            _, frame, in_car, _, received = self.feed.sample()
            self.feed.set_background(not self.game_active)
            visible = in_car and self.game_active
            self.set_driving_visibility(visible)
            if visible:
                if started >= self.hover_at:
                    self.update_hover()
                    self.hover_at = started+.05
                if started >= self.raise_at:
                    self.user.SetWindowPos(self.hwnd, w.HWND(-1), 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002)
                    self.raise_at = started+.5
                values = frame['values'] if frame is not None and started-received <= .1 else None
                self.render(values)
            # The 8 s graph scrolls one pixel per ~34 ms. Sampling stays at 120 Hz.
            interval = 30 if visible else 100
        except Exception as exc:
            log_overlay_error('pedal', exc)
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
        if self.show_event:
            self.kernel.CloseHandle(self.show_event)
            self.show_event = None
        self.root.destroy()



if __name__ == '__main__':
    kernel = c.WinDLL('kernel32', use_last_error=True)
    kernel.CreateMutexW.argtypes = [c.c_void_p, w.BOOL, w.LPCWSTR]
    kernel.CreateMutexW.restype = w.HANDLE
    kernel.CloseHandle.argtypes = [w.HANDLE]
    instance = kernel.CreateMutexW(None, False, 'Local\\RFactorOverlaysApp')
    if not instance:
        raise c.WinError(c.get_last_error())
    if c.get_last_error() == 183:
        kernel.CreateEventW.argtypes = [c.c_void_p, w.BOOL, w.BOOL, w.LPCWSTR]
        kernel.CreateEventW.restype = w.HANDLE
        kernel.SetEvent.argtypes = [w.HANDLE]
        for event_name in ('Local\\RFactorOverlaysShow', 'Local\\RFactorPedalHUDShow'):
            event = kernel.CreateEventW(None, False, False, event_name)
            if event:
                kernel.SetEvent(event)
                kernel.CloseHandle(event)
        kernel.CloseHandle(instance)
        sys.exit(0)
    try:
        root = tk.Tk()
        app = PedalOverlay(root, source='device' if '--device' in sys.argv else 'rfactor')
        root.mainloop()
    finally:
        kernel.CloseHandle(instance)
