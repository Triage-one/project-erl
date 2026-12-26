"""Independent in-game overlay app. Never initializes gamepad, vJoy or telemetry recording."""
import argparse
import ctypes as c
from ctypes import wintypes as w
import os
from pathlib import Path
import queue
import subprocess
import sys
import threading

from desktop_ui import tk
from tkinter import ttk
from telemetry_hud import TelemetryHUD
from hud_layout import LAYOUT_PATH
from game_config import fallback_path, game_directory, save_game_directory, valid_game


def parse_args(argv=None):
    parser = argparse.ArgumentParser(add_help=False)
    parser.add_argument('--managed', action='store_true')
    parser.add_argument('--parent-pid', type=int, default=None)
    parser.add_argument('--game-dir', type=str, default=None)
    args, _ = parser.parse_known_args(argv)
    return args


class OverlayApplication:
    def __init__(self, root, hud_factory=TelemetryHUD, managed=False, game_dir=None):
        self.root = root
        self.managed = bool(managed)
        self.closed = False
        self.restart_requested = False
        self.setup_busy = False
        self.setup_events = queue.Queue()
        self.setup_window = None
        if game_dir:
            os.environ['RFACTOR_GAME'] = str(game_dir)
            self.pending_game = Path(game_dir)
        else:
            self.pending_game = game_directory()
        self.close_pending = False
        if hud_factory is TelemetryHUD:
            self.huds = hud_factory(root, managed=self.managed)
        else:
            self.huds = hud_factory(root)
        root.title('rFactor Oyun İçi Paneller')
        style = ttk.Style(root)
        style.theme_use('clam')
        style.configure('TFrame', background='#f1f4f8')
        style.configure('TLabel', background='#f1f4f8', foreground='#18283d', font=('Segoe UI', 10))
        style.configure('TButton', font=('Segoe UI', 10), padding=(10, 6))
        root.configure(background='#f1f4f8')
        ttk.Label(root, text='rFactor Oyun İçi Paneller', font=('Segoe UI', 20, 'bold')).pack(anchor='w', padx=20, pady=(14, 0))
        ttk.Label(root, text='Tüm rFactor 1 sürümleri ve modları ile uyumlu • Bağımsız HUD uygulaması').pack(anchor='w', padx=20)
        actions = ttk.Frame(root)
        actions.pack(anchor='w', padx=20, pady=(8, 0))
        self.setup_button = None
        if not self.managed:
            self.setup_button = ttk.Button(actions, text='Oyun klasörü / Eklenti kurulumu', command=self.open_setup)
            self.setup_button.pack(side='left')
        ttk.Button(actions, text='Panel konumlarını sıfırla', command=self.reset_layout).pack(side='left', padx=(0 if self.managed else 8, 0))
        self.huds.controls(root)
        if self.managed:
            root.withdraw()
        self.fit_window()
        root.protocol('WM_DELETE_WINDOW', self.hide_window if self.managed else self.close)
        self.hud_timer = root.after(250, self.start_huds)

    def hide_window(self):
        if not self.closed:
            self.root.withdraw()

    def reset_layout(self):
        for path in (LAYOUT_PATH, fallback_path(LAYOUT_PATH)):
            try:
                path.unlink(missing_ok=True)
            except OSError:
                pass
        if hasattr(self.huds, 'set_locked'):
            self.huds.set_locked(False, persist=False)
        for name in ('delta', 'pedals', 'standings', 'track_map', 'vehicle_status', 'driving', 'pit_menu'):
            panel = getattr(self.huds, name, None)
            if panel is not None and not getattr(panel, 'closed', True):
                panel.show()

    def fit_window(self):
        """Open just large enough for the panels and never narrower than the screen height allows."""
        root = self.root
        width, height = root.winfo_screenwidth()-40, root.winfo_screenheight()-120
        fitting = 4
        for columns in (1, 2, 3, 4):
            self.huds.place_controls(columns)
            root.update_idletasks()
            if root.winfo_reqheight() <= height:
                fitting = columns
                break
        fitting = min(fitting, max(1, (width-30)//self.huds.box_width))
        self.huds.place_controls(max(2, fitting))
        root.update_idletasks()
        root.geometry(f'{min(root.winfo_reqwidth(), width)}x{min(root.winfo_reqheight(), height)}+20+20')
        root.minsize(fitting*self.huds.box_width+30, 300)
        self.grow_pending = None
        root.bind('<Configure>', self.keep_visible, add='+')

    def keep_visible(self, event):
        if event.widget is self.root and self.grow_pending is None:
            self.grow_pending = self.root.after_idle(self.grow)

    def grow(self):
        """Fewer columns make the list taller; lengthen the window up to the screen."""
        self.grow_pending = None
        root = self.root
        if self.closed or root.state() == 'zoomed':
            return
        needed = min(root.winfo_reqheight(), root.winfo_screenheight()-120)
        if root.winfo_height() < needed:
            root.geometry(f'{root.winfo_width()}x{needed}')

    def start_huds(self):
        self.hud_timer = None
        if self.closed:
            return
        if self.managed or valid_game(self.pending_game):
            self.huds.start_all()
        else:
            self.open_setup()

    def open_setup(self):
        if self.managed:
            return
        from tkinter import filedialog
        if self.setup_window is not None and self.setup_window.winfo_exists():
            self.setup_window.deiconify()
            self.setup_window.lift()
            return
        self.setup_window = window = tk.Toplevel(self.root)
        window.title('rFactor kurulumu')
        window.geometry('720x300')
        body = ttk.Frame(window, padding=20)
        body.pack(fill='both', expand=True)
        ttk.Label(body, text='rFactor klasörünü seç', font=('Segoe UI', 16, 'bold')).pack(anchor='w')
        ttk.Label(body, text='rFactor.exe dosyasının bulunduğu klasörü seç. Çalışan oyun ayrıca otomatik algılanır.').pack(anchor='w', pady=8)
        game_label = ttk.Label(body, text=str(self.pending_game) if valid_game(self.pending_game) else 'Oyun klasörü seçilmedi', wraplength=660)
        game_label.pack(anchor='w', pady=8)
        self.setup_status = ttk.Label(body, text='', wraplength=660)
        def browse():
            folder = filedialog.askdirectory(parent=window, title='rFactor.exe bulunan klasörü seç')
            if folder:
                if valid_game(folder):
                    self.pending_game = Path(folder)
                    game_label.configure(text=folder)
                else:
                    self.setup_status.configure(text='Bu klasörde rFactor.exe ve GameData bulunamadı.')
        buttons = ttk.Frame(body)
        buttons.pack(fill='x', pady=8)
        ttk.Button(buttons, text='Klasör seç', command=browse).pack(side='left')
        ttk.Button(buttons, text='Kaydet ve yeniden başlat', command=self.save_game).pack(side='left', padx=6)
        ttk.Button(buttons, text='Eklentileri kur ve yeniden başlat', command=self.install_plugins).pack(side='left')
        self.setup_status.pack(anchor='w', pady=8)

    def save_game(self):
        if self.setup_busy:
            return
        try:
            self.pending_game = save_game_directory(self.pending_game)
        except (OSError, ValueError) as exc:
            self.setup_status.configure(text=str(exc))
            return
        os.environ['RFACTOR_GAME'] = str(self.pending_game)
        self.restart_requested = True
        self.close()

    def install_plugins(self):
        if self.setup_busy:
            return
        self.setup_busy = True
        self.setup_status.configure(text='Eklentiler kuruluyor… Oyun kapalı olmalı.')
        game = self.pending_game
        def work():
            try:
                from telemetry_install import install_plugins
                result = install_plugins(game)
                save_game_directory(game)
                self.setup_events.put((True, result))
            except Exception as exc:
                self.setup_events.put((False, str(exc)))
        threading.Thread(target=work, name='Overlay setup', daemon=True).start()
        self.poll_setup()

    def poll_setup(self):
        if self.closed:
            return
        try:
            success, text = self.setup_events.get_nowait()
        except queue.Empty:
            self.root.after(100, self.poll_setup)
            return
        self.setup_busy = False
        if self.setup_window is not None and self.setup_window.winfo_exists():
            self.setup_status.configure(text=text)
        if self.close_pending:
            self.close()
        elif success:
            os.environ['RFACTOR_GAME'] = str(self.pending_game)
            self.restart_requested = True
            self.close()

    def close(self):
        if self.closed or self.setup_busy:
            return
        if self.hud_timer:
            self.root.after_cancel(self.hud_timer)
            self.hud_timer = None
        self.huds.close()
        self.closed = True
        self.root.destroy()


def main(argv=None):
    args = parse_args(argv)
    if args.game_dir:
        os.environ['RFACTOR_GAME'] = args.game_dir
    kernel = c.WinDLL('kernel32', use_last_error=True)
    kernel.CreateMutexW.argtypes = [c.c_void_p, w.BOOL, w.LPCWSTR]
    kernel.CreateMutexW.restype = w.HANDLE
    kernel.CreateEventW.argtypes = [c.c_void_p, w.BOOL, w.BOOL, w.LPCWSTR]
    kernel.CreateEventW.restype = w.HANDLE
    kernel.SetEvent.argtypes = [w.HANDLE]
    kernel.ResetEvent.argtypes = [w.HANDLE]
    kernel.WaitForSingleObject.argtypes = [w.HANDLE, w.DWORD]
    kernel.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
    kernel.OpenProcess.restype = w.HANDLE
    kernel.CloseHandle.argtypes = [w.HANDLE]
    mutex = kernel.CreateMutexW(None, False, 'Local\\RFactorOverlaysApp')
    if not mutex:
        raise c.WinError(c.get_last_error())
    exists = c.get_last_error() == 183
    event = kernel.CreateEventW(None, False, False, 'Local\\RFactorOverlaysShow')
    quit_event = kernel.CreateEventW(None, False, False, 'Local\\RFactorOverlaysQuit')
    parent_handle = None
    app = None
    try:
        if not event or not quit_event:
            raise c.WinError(c.get_last_error())
        if exists:
            if not args.managed:
                kernel.SetEvent(event)
            return
        if args.parent_pid is not None and args.parent_pid > 0:
            parent_handle = kernel.OpenProcess(0x00100000, False, args.parent_pid)  # SYNCHRONIZE
            if not parent_handle:
                if c.get_last_error() == 87:  # ERROR_INVALID_PARAMETER: process already exited
                    return
        root = tk.Tk()
        if args.managed:
            root.withdraw()
        app = OverlayApplication(root, managed=args.managed, game_dir=args.game_dir)

        def poll_events():
            if app.closed:
                return
            if kernel.WaitForSingleObject(quit_event, 0) == 0:
                if app.setup_busy:
                    app.close_pending = True
                else:
                    app.close()
                    return
            if parent_handle and kernel.WaitForSingleObject(parent_handle, 0) == 0:
                if app.setup_busy:
                    app.close_pending = True
                else:
                    app.close()
                    return
            if kernel.WaitForSingleObject(event, 0) == 0:
                root.deiconify()
                root.lift()
            root.after(250, poll_events)

        root.after(250, poll_events)
        root.mainloop()
    finally:
        if parent_handle:
            kernel.CloseHandle(parent_handle)
        if quit_event:
            kernel.CloseHandle(quit_event)
        if event:
            kernel.CloseHandle(event)
        kernel.CloseHandle(mutex)
    if app is not None and app.restart_requested:
        python = Path(sys.executable).with_name('pythonw.exe')
        if not python.exists():
            python = Path(sys.executable)
        entry = Path(__file__).resolve().with_name('Oyun Ici Paneller.pyw')
        if not entry.exists():
            entry = Path(__file__).resolve()
        cmd = [str(python), str(entry)]
        if args.managed:
            cmd.append('--managed')
        if args.parent_pid is not None:
            cmd.extend(['--parent-pid', str(args.parent_pid)])
        restart_game = str(app.pending_game) if app.pending_game else args.game_dir
        env = os.environ.copy()
        if restart_game:
            cmd.extend(['--game-dir', restart_game])
            os.environ['RFACTOR_GAME'] = restart_game
            env['RFACTOR_GAME'] = restart_game
        subprocess.Popen(cmd, cwd=Path(__file__).parent, env=env,
                         creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))


if __name__ == '__main__':
    main()
