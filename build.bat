@echo off
rem Rebuilds "Tribes Vengeance Checkup.exe" from this source with the C# compiler
rem that is already part of Windows (.NET Framework 4.8). Nothing to download.
rem Run it from the source folder. The result lands next to this file.
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (echo Couldn't find the .NET Framework C# compiler. & pause & exit /b 1)
cd /d "%~dp0"
"%CSC%" /nologo /target:winexe /optimize+ /out:"Tribes Vengeance Checkup.exe" /win32icon:app.ico /win32manifest:app.manifest /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll src\*.cs TvStyle.cs
if errorlevel 1 (echo Build failed. & pause & exit /b 1)
echo Built "Tribes Vengeance Checkup.exe"
pause
