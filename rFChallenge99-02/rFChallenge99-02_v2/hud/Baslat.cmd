@echo off
cd /d "%~dp0"
set "PYTHONHOME=%~dp0_python"
set "PYTHONPATH="
set "TCL_LIBRARY="
set "TK_LIBRARY="
start "" "%~dp0_python\pythonw.exe" "%~dp0Oyun Ici Paneller.pyw"
