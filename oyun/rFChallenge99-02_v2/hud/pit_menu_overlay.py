"""Passive pit menu mirror: all gamepad controls remain owned by rFactor."""
import ctypes as c
from ctypes import wintypes as w
import time

from desktop_ui import tk
from delta_overlay import DeltaOverlay
from delta_runtime import TelemetryFeed, log_overlay_error
from game_visibility import GameForeground
from hud_geometry import HUD_BACKGROUND, rounded_points
from hud_layout import active_monitor_rect, has_saved_position, panel_position, save_panel_position
from pit_menu_data import RFactorPitMenu, visible_rows


class PitMenuOverlay:
    FRAME_HOLD_S = 0.65
    configure_item = DeltaOverlay.configure_item
    apply_lock_style = DeltaOverlay.apply_lock_style
    set_locked = DeltaOverlay.set_locked
    right_click_close = DeltaOverlay.right_click_close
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
        self.last_frame = None
        self.last_frame_at = 0.0
        self.dragged = False
        self._monitor_rect = active_monitor_rect(root.winfo_screenwidth(), root.winfo_screenheight())
        self.width = min(410, max(320, round(self._monitor_rect[2]*.1823)))
        self.scale = s = self.width/350
        self.height = round(58*s)
        root.title('Pit menusu HUD')
        root.overrideredirect(True)
        root.attributes('-topmost', True)
        root.attributes('-transparentcolor', '#010203')
        root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        self.canvas = cv = tk.Canvas(root, width=self.width, height=self.height, bg='#010203', highlightthickness=0)
        cv.pack()
        self.background = cv.create_polygon(*rounded_points(0, 0, 350, 58, 7), fill=HUD_BACKGROUND, outline='')
        cv.create_text(12, 15, text='P\u0130T AYARLARI', anchor='w', fill='#d9e3ee', font=('Verdana', -round(11*s), 'bold'))
        cv.create_text(338, 15, text='GAMEPAD', anchor='e', fill='#8999ab', font=('Verdana', -round(9*s), 'bold'))
        cv.create_line(10, 30, 340, 30, fill='#2a3643')
        self.row_items = []
        for index in range(8):
            y = 34+index*24
            band = cv.create_rectangle(6, y, 344, y+23, fill=HUD_BACKGROUND, outline='', state='hidden')
            marker = cv.create_rectangle(6, y, 9, y+23, fill='#20e878', outline='', state='hidden')
            title = cv.create_text(16, y+12, anchor='w', fill='#d9e3ee', font=('Verdana', -round(10*s), 'bold'), state='hidden')
            value = cv.create_text(334, y+12, anchor='e', fill='#ffffff', font=('Verdana', -round(11*s), 'bold'), state='hidden')
            self.row_items.append((band, marker, title, value))
        self.footer = cv.create_text(175, 48, text='\u25b2 \u25bc  SE\u00c7    \u25c0 \u25b6  DE\u011e\u0130\u015eT\u0130R', fill='#8999ab', font=('Verdana', -round(9*s), 'bold'))
        self.drawn_height = None
        cv.scale('all', 0, 0, s, s)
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
        self.feed = TelemetryFeed(RFactorPitMenu(), active_period=.05)
        self.tick()

    def default_position(self):
        self._monitor_rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
        return panel_position('pit_menu', self.root.winfo_screenwidth(), self.root.winfo_screenheight(),
                              self.width, self.height, monitor_rect=self._monitor_rect)

    def show(self):
        self.dragged = False
        self.root.geometry(self.default_position())
        self.raise_at = 0

    def drag_end(self, event):
        if self.closed or not self.root.winfo_exists() or not hasattr(self, 'drag'):
            return
        position = getattr(self, 'drag_position', (self.root.winfo_x(), self.root.winfo_y()))
        origin = getattr(self, 'drag_origin', position)
        del self.drag
        if not self.locked and position != origin:
            self.dragged = True
            save_panel_position('pit_menu', *position, self.root.winfo_screenwidth(), self.root.winfo_screenheight(), self.width)

    def render(self, frame):
        rows = visible_rows(frame)
        logical_height = 58+24*len(rows)
        if logical_height != self.drawn_height:
            self.drawn_height = logical_height
            self.height = round(logical_height*self.scale)
            self.canvas.configure(height=self.height)
            self.canvas.coords(self.background, *[v*self.scale for v in rounded_points(0, 0, 350, logical_height, 7)])
            self.canvas.coords(self.footer, 175*self.scale, (logical_height-10)*self.scale)
            # Preserve dragged/saved position when row count changes; keep bottom-aligned default only before dragging.
            if self.dragged or has_saved_position('pit_menu'):
                self.root.geometry(f'{self.width}x{self.height}')
            else:
                self.root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        for index, (band, marker, title, value) in enumerate(self.row_items):
            if index >= len(rows):
                for item in (band, marker, title, value):
                    self.configure_item(item, state='hidden')
                continue
            row = rows[index]
            color = '#20e878' if row['selected'] else '#d9e3ee' if row['editable'] else '#8999ab'
            self.configure_item(band, state='normal', fill='#203b30' if row['selected'] else HUD_BACKGROUND)
            self.configure_item(marker, state='normal' if row['selected'] else 'hidden')
            self.configure_item(title, state='normal', text=row['label'], fill=color)
            self.configure_item(value, state='normal', text=row['value'], fill=color)

    def tick(self):
        if self.closed:
            return
        started = time.monotonic()
        interval = 100
        try:
            _, frame, in_car, _, received = self.feed.sample()
            active = self.foreground.is_game_active()
            self.feed.set_background(not active)
            if frame is not None and started-received <= self.FRAME_HOLD_S:
                self.last_frame, self.last_frame_at = frame, received
            held = self.last_frame if (self.last_frame is not None and started-self.last_frame_at <= self.FRAME_HOLD_S) else None
            visible = in_car and active and held is not None and held['open']
            if not visible and not self.auto_hidden:
                self.root.withdraw()
                self.auto_hidden = True
                if not in_car or not active or (held is not None and not held['open']):
                    self.last_frame = None
            elif visible and self.auto_hidden:
                if not self.dragged and not has_saved_position('pit_menu'):
                    rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
                    if rect != self._monitor_rect:
                        self._monitor_rect = rect
                        self.root.geometry(f'{self.width}x{self.height}{self.default_position()}')
                self.root.deiconify()
                self.auto_hidden = False
            if visible:
                self.render(held)
                if started >= self.raise_at:
                    self.user.SetWindowPos(self.hwnd, w.HWND(-1), 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002)
                    self.raise_at = started+.5
            interval = 50 if active else 100
        except Exception as exc:
            log_overlay_error('pit_menu', exc)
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
