@echo off
rem Builds and starts the DOS coordinate display (DOSBox title bar).
cd /d "%~dp0"
taskkill /im DosCoords.exe /f >nul 2>&1
"%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x86 /out:DosCoords.exe DosCoords.cs
if errorlevel 1 (pause & exit /b 1)
start "" DosCoords.exe
