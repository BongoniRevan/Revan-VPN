@echo off
rem Makes RevanVPN.exe from the source files in this folder, with the C# compiler that is part of Windows.
cd /d "%~dp0"
if not exist MainForm.cs (
  echo Extract the whole zip first: right-click it and choose "Extract All". Then open this file again.
  pause
  exit /b 1
)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /optimize /target:winexe /out:RevanVPN.exe /win32manifest:app.manifest /win32icon:app.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.ServiceProcess.dll *.cs
if errorlevel 1 (
  echo.
  echo It didn't work. Send a screenshot of this window.
) else (
  echo.
  echo APP READY. Open RevanVPN.exe in this folder.
)
pause
