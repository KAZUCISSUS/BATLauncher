@echo off
chcp 65001 >nul
set PYTHONUTF8=1
cd /d "%~dp0"
where py >nul 2>&1
if errorlevel 1 (
    python "%~dp0Update_SunoRecorder.py"
) else (
    py -3 "%~dp0Update_SunoRecorder.py"
)
pause
