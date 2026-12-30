@echo off
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /codepage:65001 /out:PS3PkgCatcher.exe PS3PkgCatcher.cs Organize.cs
if errorlevel 1 (echo Build failed. & pause & exit /b 1)
PS3PkgCatcher.exe %*
pause
