@echo off
setlocal
set "BL_AGENT=%~dp0StartAgent.bat"
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([IO.Path]::Combine([Environment]::GetFolderPath('Startup'),'BATLauncher BMAX Agent.lnk')); $s.TargetPath=$env:BL_AGENT; $s.WorkingDirectory=[IO.Path]::GetDirectoryName($env:BL_AGENT); $s.Save()"
if errorlevel 1 (echo Startup installation failed.) else (echo Agent will start at Windows user logon.)
pause
