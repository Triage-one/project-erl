"""Lifecycle and controls for game-only HUDs, owned by the overlay app."""
from desktop_ui import tk
from tkinter import ttk

from delta_overlay import DeltaOverlay
from pedal_overlay import PedalOverlay
from standings_overlay import StandingsOverlay
from track_map_overlay import TrackMapOverlay
from vehicle_status_overlay import VehicleStatusOverlay
from driving_overlay import DrivingOverlay
from pit_menu_overlay import PitMenuOverlay
from hud_layout import is_layout_locked, save_layout_locked


class TelemetryHUD:
    def __init__(self, root, managed=False):
        self.root = root
        self.managed = bool(managed)
        self.locked = is_layout_locked()
        self.lock_var = None
        self.delta = self.pedals = None
        self.standings = None
        self.track_map = None
        self.vehicle_status = None
        self.driving = None
        self.pit_menu = None

    def set_locked(self, locked, persist=True):
        self.locked = bool(locked)
        if self.lock_var is not None:
            self.lock_var.set(self.locked)
        if persist:
            save_layout_locked(self.locked)
        for name in ('delta', 'pedals', 'standings', 'track_map', 'vehicle_status', 'driving', 'pit_menu'):
            panel = getattr(self, name, None)
            if panel is not None and not getattr(panel, 'closed', True) and hasattr(panel, 'set_locked'):
                panel.set_locked(self.locked)

    def start_all(self):
        self.start_delta()
        self.start_pedals()
        self.start_standings()
        self.start_track_map()
        self.start_vehicle_status()
        self.start_driving()
        self.start_pit_menu()

    def start_pit_menu(self):
        if self.pit_menu is None or self.pit_menu.closed:
            self.pit_menu = PitMenuOverlay(tk.Toplevel(self.root), managed=self.managed, locked=self.locked)

    def stop_pit_menu(self):
        if self.pit_menu is not None:
            self.pit_menu.close()
            self.pit_menu = None

    def restore_pit_menu(self):
        self.start_pit_menu()
        self.pit_menu.show()

    def start_driving(self):
        if self.driving is None or self.driving.closed:
            self.driving = DrivingOverlay(tk.Toplevel(self.root), managed=self.managed, locked=self.locked)

    def stop_driving(self):
        if self.driving is not None:
            self.driving.close()
            self.driving = None

    def restore_driving(self):
        self.start_driving()
        self.driving.show()

    def start_vehicle_status(self):
        if self.vehicle_status is None or self.vehicle_status.closed:
            self.vehicle_status = VehicleStatusOverlay(tk.Toplevel(self.root), managed=self.managed, locked=self.locked)

    def stop_vehicle_status(self):
        if self.vehicle_status is not None:
            self.vehicle_status.close()
            self.vehicle_status = None

    def restore_vehicle_status(self):
        self.start_vehicle_status()
        self.vehicle_status.show()

    def start_track_map(self):
        if self.track_map is None or self.track_map.closed:
            self.track_map = TrackMapOverlay(tk.Toplevel(self.root), managed=self.managed, locked=self.locked)

    def stop_track_map(self):
        if self.track_map is not None:
            self.track_map.close()
            self.track_map = None

    def restore_track_map(self):
        self.start_track_map()
        self.track_map.show()

    def start_standings(self):
        if self.standings is None or self.standings.closed:
            self.standings = StandingsOverlay(tk.Toplevel(self.root), managed=self.managed, locked=self.locked)

    def stop_standings(self):
        if self.standings is not None:
            self.standings.close()
            self.standings = None

    def restore_standings(self):
        self.start_standings()
        self.standings.show()

    def start_delta(self):
        if self.delta is None or self.delta.closed:
            self.delta = DeltaOverlay(tk.Toplevel(self.root), managed=self.managed, locked=self.locked)

    def start_pedals(self):
        if self.pedals is None or self.pedals.closed:
            self.pedals = PedalOverlay(tk.Toplevel(self.root), source='rfactor', managed=self.managed, locked=self.locked)

    def stop_delta(self):
        if self.delta is not None:
            self.delta.close()
            self.delta = None

    def stop_pedals(self):
        if self.pedals is not None:
            self.pedals.close()
            self.pedals = None

    def restore_delta(self):
        self.start_delta()
        self.delta.show()

    def restore_pedals(self):
        self.start_pedals()
        self.pedals.show()

    def reset_reference(self):
        self.start_delta()
        self.delta.reset_reference()

    def controls(self, window, columns=2):
        info = ttk.Label(window, text='Paneller yalnızca rFactor öndeyken görünür. Alt-Tab sırasında geçmiş korunur.', wraplength=600)
        info.pack(padx=20, pady=16)
        grid = ttk.Frame(window)
        grid.pack(fill='x', padx=15)
        boxes = []
        for title, start, stop, restore in [('Tur farkı (Seansın en iyisi)', self.start_delta, self.stop_delta, self.restore_delta),
                                           ('Gaz / fren', self.start_pedals, self.stop_pedals, self.restore_pedals),
                                           ('Sıralama', self.start_standings, self.stop_standings, self.restore_standings),
                                           ('Pist haritası', self.start_track_map, self.stop_track_map, self.restore_track_map),
                                           ('Araç durumu', self.start_vehicle_status, self.stop_vehicle_status, self.restore_vehicle_status),
                                           ('Vites / hız', self.start_driving, self.stop_driving, self.restore_driving),
                                           ('Pit menüsü', self.start_pit_menu, self.stop_pit_menu, self.restore_pit_menu)]:
            box = ttk.LabelFrame(grid, text=title, padding=12)
            boxes.append(box)
            for text, command in [('Etkinleştir', start), ('Durdur', stop), ('Kayıtlı konum', restore)]:
                ttk.Button(box, text=text, command=command).pack(side='left', padx=4)
        footer = ttk.Frame(window)
        footer.pack(pady=12)
        self.lock_var = tk.BooleanVar(value=self.locked)
        ttk.Checkbutton(
            footer,
            text='Panelleri kilitle (tıklama geçir)',
            variable=self.lock_var,
            command=lambda: self.set_locked(self.lock_var.get()),
        ).pack(side='left', padx=(0, 12))
        ttk.Button(footer, text='Delta referansını sıfırla', command=self.reset_reference).pack(side='left')
        grid.update_idletasks()
        self.box_width = max(box.winfo_reqwidth() for box in boxes)+10
        self.columns = None

        def place(count):
            # Side by side as far as the window allows; fewer columns when narrower.
            count = max(1, min(4, count))
            if count == self.columns:
                return
            self.columns = count
            for index, box in enumerate(boxes):
                box.grid(row=index//count, column=index % count, sticky='nsew', padx=5, pady=5)
            for column in range(4):
                grid.columnconfigure(column, weight=int(column < count), uniform='box' if column < count else '')
        self.place_controls = place
        place(columns)
        def resized(event):
            place(event.width//self.box_width)
            info.configure(wraplength=max(200, event.width-20))
        grid.bind('<Configure>', resized)

    def close(self):
        self.stop_delta()
        self.stop_pedals()
        self.stop_standings()
        self.stop_track_map()
        self.stop_vehicle_status()
        self.stop_driving()
        self.stop_pit_menu()
