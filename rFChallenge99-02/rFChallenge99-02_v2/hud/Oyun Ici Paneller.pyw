"""Standalone rFactor Oyun İçi Paneller entry point with visible startup error reporting."""
import os
from pathlib import Path
import sys


def _write_startup_error(text):
    candidates = [
        Path(__file__).resolve().parent/'runtime'/'overlay-startup-error.log',
        Path(os.environ.get('LOCALAPPDATA') or Path.home())/'Rf1Launcher'/'hud'/'runtime'/'overlay-startup-error.log',
    ]
    for report in candidates:
        try:
            report.parent.mkdir(parents=True, exist_ok=True)
            report.write_text(text, encoding='utf-8')
            return report
        except OSError:
            continue
    return None


try:
    from overlay_app import main
    main()
except Exception:
    import ctypes
    import traceback
    report = _write_startup_error(traceback.format_exc())
    if '--managed' not in sys.argv:
        detail = str(report) if report is not None else 'yazılamadı'
        ctypes.windll.user32.MessageBoxW(None, 'Oyun İçi Paneller açılamadı. Hata kaydı: '+detail, 'rFactor Oyun İçi Paneller', 0x10)
