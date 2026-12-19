@echo off
setlocal
cd /d "%~dp0"
py -3 -m venv "%LOCALAPPDATA%\BATLauncher\BMAX\venv"
if errorlevel 1 goto fail
set "PY=%LOCALAPPDATA%\BATLauncher\BMAX\venv\Scripts\python.exe"
"%PY%" -m pip install playwright
if errorlevel 1 goto fail
"%PY%" agent.py --setup
if errorlevel 1 goto fail
echo Setup complete. Run Probe.bat first.
pause
exit /b 0
:fail
echo Setup failed. Python 3.9+ and network access are required.
pause
exit /b 1
