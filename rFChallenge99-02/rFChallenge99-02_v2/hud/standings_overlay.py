"""Lightweight standings overlay using the existing delta HUD visual language."""
import ctypes as c
from ctypes import wintypes as w
import time

from desktop_ui import tk
from tkinter.font import Font
from delta_overlay import DeltaOverlay
from delta_runtime import TelemetryFeed, log_overlay_error
from game_visibility import GameForeground
from hud_geometry import HUD_BACKGROUND, rounded_points
from hud_layout import active_monitor_rect, has_saved_position, panel_position, save_panel_position
from standings_data import RFactorStandingsTelemetry, display_rows, session_label, session_progress


class StandingsOverlay:
    configure_item = DeltaOverlay.configure_item
    GREEN = DeltaOverlay.GREEN
    RED = DeltaOverlay.RED
    PURPLE = '#b34dff'  # saturated: the pale lilac read as see-through
    ROWS = 6
    W = 420  # logical width; scale still comes from the original 350 design
    # place, name, time, gap, extra: best lap in the race, laps driven elsewhere.
    COLUMNS = {False: (22, 44, 290, 380, 225), True: (22, 44, 250, 390, 325)}
    NAME_WIDTH = {False: 150, True: 165}
    # Lap times turn green/purple: full colour when set, then dimmer but readable.
    FLASH, FADE_END, DIM = 1.0, 4.0, .85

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
        self.signature = None
        self._monitor_rect = active_monitor_rect(root.winfo_screenwidth(), root.winfo_screenheight())
        self.scale = s = min(405, max(315, round(self._monitor_rect[2]*.1823)))/350
        self.width = round(self.W*s)
        self.mark_started = {}
        self.fading = False
        self.height = round(54*s)
        self.visible_rows = None
        root.title('Sıralama HUD')
        root.overrideredirect(True)
        root.attributes('-topmost', True)
        root.attributes('-transparentcolor', '#010203')
        root.geometry(f'{self.width}x{self.height}{self.default_position()}')
        self.canvas = cv = tk.Canvas(root, width=self.width, height=self.height,
                                     bg='#010203', highlightthickness=0)
        cv.pack()
        self.font = Font(root, family='Verdana', size=-round(11*s), weight='bold')
        self.small_font = Font(root, family='Verdana', size=-round(10*s), weight='bold')
        self.surface = cv.create_polygon(*rounded_points(0, 0, self.W, 54, 5), fill=HUD_BACKGROUND, outline='')
        # One slim header replaces the title and separate column-heading row.
        self.mode = cv.create_text(10, 14, anchor='w', text='', fill='#8999ab', font=self.small_font)
        self.time_header = cv.create_text(290, 14, anchor='center', text='EN İYİ TUR', fill='#8999ab', font=self.small_font)
        self.best_header = cv.create_text(325, 14, anchor='center', text='EN İYİ', fill='#8999ab',
                                          font=self.small_font, state='hidden')
        self.gap_header = cv.create_text(380, 14, anchor='center', text='FARK', fill='#8999ab', font=self.small_font)
        cv.create_line(10, 27, self.W-10, 27, fill='#2a3643')
        self.items = []
        for index in range(self.ROWS):
            y = 39+20*index
            bg = cv.create_rectangle(4, y-9, self.W-4, y+9, fill=HUD_BACKGROUND, outline='', state='hidden')
            accent = cv.create_rectangle(4, y-9, 6, y+9, fill=self.GREEN, outline='', state='hidden')
            texts = [cv.create_text(x, y, anchor=anchor, text='', fill='#ffffff', font=self.font, state='hidden')
                     for x, anchor in zip(self.COLUMNS[False], ('center', 'w', 'center', 'center', 'center'))]
            self.items.append((bg, accent, texts))
        self.notice = cv.create_text(self.W/2, 39, text='Sıralama bekleniyor', fill='#8999ab', font=self.font)
        self.leader_separator = cv.create_text(self.W/2, 58, text='• • •', fill='#cbd5e1',
                                               font=self.small_font, state='hidden')
        self.separator_lines = [cv.create_line(left, 58, right, 58, fill='#536170', state='hidden')
                                for left, right in ((14, self.W/2-29), (self.W/2+29, self.W-14))]
        close = cv.create_text(self.W-7, 14, text='×', fill='#cbd5e1', font=self.font, tags='close', state='hidden')
        cv.scale('all', 0, 0, s, s)
        cv.bind('<Enter>', lambda event: cv.itemconfigure(close, state='normal' if not self.managed and not self.locked else 'hidden'))
        cv.bind('<Leave>', lambda event: cv.itemconfigure(close, state='hidden'))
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
        self.feed = TelemetryFeed(RFactorStandingsTelemetry(), active_period=.2)
        self.tick()

    def default_position(self):
        self._monitor_rect = active_monitor_rect(self.root.winfo_screenwidth(), self.root.winfo_screenheight())
        return panel_position('standings', self.root.winfo_screenwidth(), self.root.winfo_screenheight(),
                              self.width, self.height, monitor_rect=self._monitor_rect)

    def show(self):
        self.root.geometry(self.default_position())
        self.raise_at = 0

    apply_lock_style = DeltaOverlay.apply_lock_style
    set_locked = DeltaOverlay.set_locked
    right_click_close = DeltaOverlay.right_click_close
    click_close = DeltaOverlay.click_close
    drag_start = DeltaOverlay.drag_start
    drag_move = DeltaOverlay.drag_move

    def drag_end(self, event):
        if self.closed or not self.root.winfo_exists() or not hasattr(self, 'drag'):
            return
        position = getattr(self, 'drag_position', (self.root.winfo_x(), self.root.winfo_y()))
        origin = getattr(self, 'drag_origin', position)
        del self.drag
        if not self.locked and position != origin:
            save_panel_position('standings', *position, self.root.winfo_screenwidth(),
                                self.root.winfo_screenheight(), self.width)

    def fit_name(self, name, width=133):
        if self.font.measure(name) <= width*self.scale:
            return name
        while name and self.font.measure(name+'…') > width*self.scale:
            name = name[:-1]
        return name+'…'

    def mark_color(self, key, mark, text, now, default):
        """Green: latest lap is a personal best. Purple: session fastest lap."""
        if not mark:
            self.mark_started.pop(key, None)
            return default
        started = self.mark_started.get(key)
        if started is None or started[:2] != (mark, text):
            started = self.mark_started[key] = (mark, text, now)
        age = now-started[2]
        self.fading = self.fading or age < self.FADE_END
        strength = 1 if age <= self.FLASH else max(self.DIM, 1-(1-self.DIM)*(age-self.FLASH)/(self.FADE_END-self.FLASH))
        color = self.GREEN if mark == 'green' else self.PURPLE
        # Canvas items have no alpha: blend towards the panel background.
        mix = [round(int(color[i:i+2], 16)*strength+int(HUD_BACKGROUND[i:i+2], 16)*(1-strength)) for i in (1, 3, 5)]
        return '#%02x%02x%02x' % tuple(mix)

    def render(self, frame, now=None):
        now = time.monotonic() if now is None else now
        rows = display_rows(frame, self.ROWS) if frame else []
        progress = session_progress(frame) if frame else ''
        signature = (frame['session'] if frame else None, progress, tuple(rows))
        if signature == self.signature and not self.fading:
            return
        self.signature = signature
        count = max(1, len(rows))
        separated = bool(len(rows) > 1 and rows[0][0] == '1' and int(rows[1][0]) > 2)
        race = frame is not None and frame['race']
        layout = (count, separated, race)
        if layout != self.visible_rows:
            self.visible_rows = layout
            gap = 18 if separated else 0
            logical_height = 34+20*count+gap
            self.height = round(logical_height*self.scale)
            self.canvas.coords(self.surface, *(value*self.scale for value in
                               rounded_points(0, 0, self.W, logical_height, 5)))
            self.canvas.configure(height=self.height)
            # Keep the dragged position when the field grows or shrinks.
            self.root.geometry(f'{self.width}x{self.height}')
            self.configure_item(self.leader_separator, state='normal' if separated else 'hidden')
            for item in self.separator_lines:
                self.configure_item(item, state='normal' if separated else 'hidden')
            columns = self.COLUMNS[race]
            for item, x in ((self.time_header, columns[2]), (self.gap_header, columns[3]),
                            (self.best_header, columns[4])):
                self.canvas.coords(item, x*self.scale, 14*self.scale)
            self.configure_item(self.best_header, state='normal', text='EN İYİ' if race else 'TUR')
            for index, (bg, accent, texts) in enumerate(self.items):
                y = 39+20*index+(gap if index > 0 else 0)
                for item, coords in ((bg, (4, y-9, self.W-4, y+9)),
                                     (accent, (4, y-9, 6, y+9))):
                    self.canvas.coords(item, *(v*self.scale for v in coords))
                for item, x in zip(texts, columns):
                    self.canvas.coords(item, x*self.scale, y*self.scale)
        session = frame['session'] if frame else None
        mode = session_label(session) if frame else 'BEKLENİYOR'
        if progress:
            mode += ' · '+progress
        self.configure_item(self.mode, text=mode)
        self.configure_item(self.time_header, text='SON TUR' if race else 'EN İYİ TUR')
        self.configure_item(self.notice, state='hidden' if rows else 'normal')
        self.fading = False
        shown = set()
        for index, (bg, accent, texts) in enumerate(self.items):
            row = rows[index] if index < len(rows) else ('', '', '', '', False, None, None, None)
            own = row[4]
            state = 'normal' if index < len(rows) else 'hidden'
            self.configure_item(bg, state=state, fill='#23392f' if own else '#17212c' if index % 2 == 0 else HUD_BACKGROUND)
            self.configure_item(accent, state='normal' if own else 'hidden')
            for column, (item, text) in enumerate(zip(texts, row[:4]+(row[6] or '',))):
                if column == 1:
                    text = self.fit_name(text, self.NAME_WIDTH[race])
                # Own place, name and gap stay green; lap times default to white
                # so personal-best green and fastest purple show on own laps too.
                color = self.GREEN if own and column in (0, 1, 3) else '#ffffff'
                if column == 3 and not own and text != '--' and text.startswith(('+', '-')):
                    color = self.RED if text.startswith('+') else self.GREEN
                if column in (2, 4):
                    key = (row[1], column)
                    shown.add(key)
                    color = self.mark_color(key, row[5] if column == 2 else row[7], text, now, color)
                self.configure_item(item, state=state, text=text, fill=color)
        for key in set(self.mark_started)-shown:
            del self.mark_started[key]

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
                if not has_saved_position('standings'):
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
            log_overlay_error('standings', exc)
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
