@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo .NET Framework 4.x C# compiler not found.
    pause
    exit /b 1
)
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll /out:BATLauncher.exe BATLauncher.cs ConsolePanel.cs Jobs.cs OnlineUpdate.cs
if errorlevel 1 (
    echo Build failed. Close BATLauncher.exe if it is running.
    pause
    exit /b 1
)
start "" "%~dp0BATLauncher.exe"
exit /b 0
