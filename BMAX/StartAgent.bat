@echo off
setlocal
cd /d "%~dp0"
"%LOCALAPPDATA%\BATLauncher\BMAX\venv\Scripts\python.exe" agent.py
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" pause
exit /b %RC%
