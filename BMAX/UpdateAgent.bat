@echo off
setlocal
cd /d "%~dp0"
"%LOCALAPPDATA%\BATLauncher\BMAX\venv\Scripts\python.exe" update_agent.py
set "RC=%ERRORLEVEL%"
pause
exit /b %RC%
