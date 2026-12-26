"""Game-only circuit map: static AIW outline, moving numbered car markers."""
from concurrent.futures import ThreadPoolExecutor
import ctypes as c
from ctypes import wintypes as w
import math
import time

from desktop_ui import tk
from delta_overlay import DeltaOverlay
from delta_runtime import TelemetryFeed, log_overlay_error
from game_visibility import GameForeground
from hud_layout import active_monitor_rect, has_saved_position, panel_position, save_panel_position
from track_map_data import RFactorMapTelemetry, load_map


class TrackMapOverlay:
    configure_item = DeltaOverlay.configure_item
    position_item = DeltaOverlay.position_item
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
        self.style_cache, self.position_cache = {}, {}
        self.track = None
        self.geometry = None
        self.pending = None
        self.executor = ThreadPoolExecutor(max_workers=1, thread_name_prefix='track-map')
        self._monitor_rect = active_monitor_rect(root.winfo_screenwidth(), root.winfo_screenheight())
        self.width = min(330, max(240, round(self._monitor_rect[2]*.1458)))
        self.height = self.width
        self.scale = s = self.width/280
        self.markers = []
        self.marker_stack = None
        self.last_frame = None
        self.last_frame_at = 0
        root.title('Pist haritasi HUD')
        root.overrideredirect(True)
        root.attributes('-topmost', True)
        root.attributes('-transparentcolor', '#010203')
        root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        self.canvas = cv = tk.Canvas(root, width=self.width, height=self.height,
                                     bg='#010203', highlightthickness=0)
        cv.pack()
        self.path_shadow = cv.create_line(0, 0, 1, 1, fill='#121a23', width=9*s, joinstyle='round', capstyle='round', state='hidden')
        self.path = cv.create_line(0, 0, 1, 1, fill='#cbd5e1', width=4*s, joinstyle='round', capstyle='round', state='hidden')
        self.start_line = cv.create_line(0, 0, 1, 1, fill='#ffffff', width=3*s, state='hidden')
        self.notice = cv.create_text(self.width/2, self.height/2, text='Harita bekleniyor', fill='#cbd5e1',
                                    font=('Verdana', -round(11*s), 'bold'), width=self.width-32)
        cv.create_text(self.width-10*s, 12*s, text='\u00d7', fill='#cbd5e1',
                       font=('Verdana', -round(14*s)), tags='close', state='hidden')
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
        self.feed = TelemetryFeed(RFactorMapTelemetry(), active_period=1/60, background_period=.2)
        self.tick()

    def default_position(self):
        self._monitor_rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
        return panel_position('track_map', self.root.winfo_screenwidth(), self.root.winfo_screenheight(),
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
            save_panel_position('track_map', *position, self.root.winfo_screenwidth(),
                                self.root.winfo_screenheight(), self.width)

    def render(self, frame):
        if frame:
            track_length = frame.get('track_length')
            track_key = (frame['track'], round(track_length) if track_length else None)
            if track_key != self.track:
                self.track = track_key
                self.geometry = None
                if self.pending:
                    self.pending.cancel()
                self.pending = self.executor.submit(load_map, frame['track'], self.width, self.height, track_length)
                for item in (self.path, self.path_shadow, self.start_line):
                    self.configure_item(item, state='hidden')
                self.configure_item(self.notice, text='Harita yukleniyor', state='normal')
        if self.pending and self.pending.done():
            try:
                self.geometry = self.pending.result()
            except (OSError, ValueError, TypeError, IndexError, AttributeError):
                self.configure_item(self.notice, text='Pist haritasi bulunamadi', state='normal')
            else:
                for item in (self.path_shadow, self.path):
                    self.position_item(item, *self.geometry.outline)
                    self.configure_item(item, state='normal')
                x, y, nx, ny = self.geometry.outline[:4]
                length = math.hypot(nx-x, ny-y)
                if length > 0:
                    dx, dy = -(ny-y)/length*6*self.scale, (nx-x)/length*6*self.scale
                    self.position_item(self.start_line, x-dx, y-dy, x+dx, y+dy)
                    self.configure_item(self.start_line, state='normal')
                self.configure_item(self.notice, state='hidden')
            self.pending = None
        cars = frame['cars'] if frame and self.geometry else []
        while len(self.markers) < len(cars):
            circle = self.canvas.create_oval(0, 0, 1, 1, fill='#64748b', outline='#121a23', width=2*self.scale, state='hidden')
            text = self.canvas.create_text(0, 0, text='', fill='#ffffff',
                                            font=('Verdana', -round(10*self.scale), 'bold'), state='hidden')
            self.markers.append((circle, text))
        for i, (circle, text) in enumerate(self.markers):
            visible = i < len(cars)
            for item in (circle, text):
                self.configure_item(item, state='normal' if visible else 'hidden')
            if not visible:
                continue
            car = cars[i]
            x, y = self.geometry.xy(car['x'], car['z'])
            # Tk draws markers on whole pixels; subpixel moves need no redraw.
            x, y = round(x), round(y)
            radius = 9*self.scale
            self.position_item(circle, x-radius, y-radius, x+radius, y+radius)
            self.position_item(text, x, y)
            self.configure_item(circle, fill=DeltaOverlay.GREEN if car['player'] else '#e6b52a' if car['place'] == 1 else '#426382')
            self.configure_item(text, text=str(car['place']), fill='#121a23' if car['player'] or car['place'] == 1 else '#ffffff')
        # Keep the player's marker above cars overlapping in the pits or on track.
        player_index = next((i for i, car in enumerate(cars) if car['player']), None)
        stack = (len(self.markers), player_index)
        if stack != self.marker_stack:
            if player_index is not None:
                for item in self.markers[player_index]:
                    self.canvas.tag_raise(item)
            self.canvas.tag_raise('close')
            self.marker_stack = stack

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
                if not has_saved_position('track_map'):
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
                # The producer can be mid-write: briefly retain the last real
                # snapshot rather than flicker. Never extrapolate missing positions.
                self.render(self.last_frame if started-self.last_frame_at <= .4 else None)
            # Markers move under a pixel per 30 ms; faster redraws show nothing new.
            interval = 30 if visible else 100
        except Exception as exc:
            log_overlay_error('track_map', exc)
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
        if self.pending:
            self.pending.cancel()
        self.executor.shutdown(wait=False, cancel_futures=True)
        self.root.destroy()
