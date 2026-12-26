"""Check foreground game identity without enumerating windows or stealing focus."""
import ctypes as c
from ctypes import wintypes as w
from pathlib import PureWindowsPath
import re


class GameForeground:
    def __init__(self, user=None, kernel=None):
        self.user = user if user is not None else c.WinDLL('user32', use_last_error=True)
        self.kernel = kernel if kernel is not None else c.WinDLL('kernel32', use_last_error=True)
        self.user.GetForegroundWindow.restype = w.HWND
        self.user.GetWindowThreadProcessId.argtypes = [w.HWND, c.POINTER(w.DWORD)]
        self.user.GetWindowTextW.argtypes = [w.HWND, w.LPWSTR, c.c_int]
        self.user.IsIconic.argtypes = [w.HWND]
        self.kernel.OpenProcess.argtypes = [w.DWORD, w.BOOL, w.DWORD]
        self.kernel.OpenProcess.restype = w.HANDLE
        self.kernel.QueryFullProcessImageNameW.argtypes = [w.HANDLE, w.DWORD, w.LPWSTR, c.POINTER(w.DWORD)]
        self.kernel.CloseHandle.argtypes = [w.HANDLE]
        self.identity = None
        self.active = False

    def is_game_active(self):
        hwnd = self.user.GetForegroundWindow()
        if not hwnd or self.user.IsIconic(hwnd):
            return False
        pid = w.DWORD()
        self.user.GetWindowThreadProcessId(hwnd, c.byref(pid))
        identity = (hwnd, pid.value)
        if identity != self.identity:
            self.identity = identity
            self.active = False
            handle = self.kernel.OpenProcess(0x1000, False, pid.value)
            if handle:
                try:
                    buffer, size = c.create_unicode_buffer(32768), w.DWORD(32768)
                    if self.kernel.QueryFullProcessImageNameW(handle, 0, buffer, c.byref(size)):
                        self.active = PureWindowsPath(buffer.value).name.lower() == 'rfactor.exe'
                        return self.active
                finally:
                    self.kernel.CloseHandle(handle)
            title = c.create_unicode_buffer(256)
            self.user.GetWindowTextW(hwnd, title, len(title))
            name = title.value.strip().lower()
            self.active = name == 'rfactor' or bool(re.fullmatch(r'rfactor\s+v?\d[\d.]*', name))
        return self.active
