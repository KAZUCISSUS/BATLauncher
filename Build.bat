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
for %%I in ("%CSC%") do set "FW=%%~dpI"
set "WPF=%FW%WPF\"
set "WB=%WPF%WindowsBase.dll"
if exist "%FW%WindowsBase.dll" set "WB=%FW%WindowsBase.dll"
set "XAML=%FW%System.Xaml.dll"
if not exist "%XAML%" set "XAML=%WPF%System.Xaml.dll"
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll /reference:System.Web.Extensions.dll /reference:Microsoft.VisualBasic.dll /reference:"%WB%" /reference:"%WPF%PresentationCore.dll" /reference:"%WPF%PresentationFramework.dll" /reference:"%WPF%WindowsFormsIntegration.dll" /reference:"%XAML%" /out:BATLauncher.exe BATLauncher.cs RemoteControl.cs LauncherSkin.cs ConsolePanel.cs Jobs.cs OnlineUpdate.cs ExplorerPane.cs ExplorerPreview.cs Mp3MapStatus.cs AudioNormalize.cs CinemaProject.cs VrKeyboard.cs MapAppearance.cs BasInitial.cs BasExpert.cs SunoGenerate.cs /resource:BasInitial.ps1,BasInitial.ps1 /resource:BasExpertHost.ps1,BasExpertHost.ps1 /resource:CinemaProject.py,CinemaProject.py /resource:WavMp3.py,WavMp3.py /resource:SunoGenerate/runner.py,SunoGenerate.runner.py /resource:SunoGenerate/manifest.json,SunoGenerate.manifest.json /resource:SunoGenerate/worker.js,SunoGenerate.worker.js /resource:SunoGenerate/page.js,SunoGenerate.page.js /resource:SunoGenerate/popup.html,SunoGenerate.popup.html /resource:SunoGenerate/popup.js,SunoGenerate.popup.js
if errorlevel 1 (
    echo Build failed. Close BATLauncher.exe if it is running.
    pause
    exit /b 1
)
start "" "%~dp0BATLauncher.exe"
exit /b 0
