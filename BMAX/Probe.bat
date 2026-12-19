@echo off
setlocal
cd /d "%~dp0"
"%LOCALAPPDATA%\BATLauncher\BMAX\venv\Scripts\python.exe" agent.py --probe
set "RC=%ERRORLEVEL%"
pause
exit /b %RC%
