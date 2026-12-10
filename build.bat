@echo off
setlocal
cd /d "%~dp0"

set "LOGDIR=%LOCALAPPDATA%\CEX\Logs"
if not exist "%LOGDIR%" mkdir "%LOGDIR%"
set "LOG=%LOGDIR%\startup.log"
>"%LOG%" echo CEX startup
ver >>"%LOG%"
tasklist /FI "IMAGENAME eq CEX.exe" | find /I "CEX.exe" >nul
if not errorlevel 1 (
 echo Close CEX from the tray first.
 pause
 exit /b 1
)
if not exist CEX.cs goto fail
if not exist CEX.ico goto fail
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
 echo .NET Framework compiler not found.>>"%LOG%"
 goto fail
)
echo Compiler: %CSC%>>"%LOG%"
"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /win32icon:CEX.ico /out:CEX.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll CEX.cs >>"%LOG%" 2>&1
if errorlevel 1 goto fail
start "" "%~dp0CEX.exe"
if errorlevel 1 goto fail
del "%LOG%" 2>nul
exit /b 0
:fail
echo CEX startup failed. See "%LOG%".
type "%LOG%"
pause
exit /b 1
