"""Shared DPI/Tcl setup with no input-device initialization."""
import ctypes as c
import os
from pathlib import Path
import sys

if sys.platform == 'win32':
    try:
        user = c.WinDLL('user32', use_last_error=True)
        user.SetProcessDpiAwarenessContext.argtypes = [c.c_void_p]
        user.SetProcessDpiAwarenessContext(c.c_void_p(-4))
    except AttributeError:
        c.windll.user32.SetProcessDPIAware()
    for name, folder in [('TCL_LIBRARY', 'tcl8.6'), ('TK_LIBRARY', 'tk8.6')]:
        library = Path(sys.base_prefix)/'tcl'/folder
        if library.is_dir():
            os.environ[name] = '//?/'+library.as_posix()

import tkinter as tk
