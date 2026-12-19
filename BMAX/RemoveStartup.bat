@echo off
powershell -NoProfile -Command "$p=[IO.Path]::Combine([Environment]::GetFolderPath('Startup'),'BATLauncher BMAX Agent.lnk'); if(Test-Path -LiteralPath $p){Remove-Item -LiteralPath $p}"
pause
