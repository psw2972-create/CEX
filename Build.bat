@echo off
setlocal
cd /d "%~dp0"
if not exist ".venv\Scripts\python.exe" py -3 -m venv .venv
if errorlevel 1 goto fail
".venv\Scripts\python.exe" -m pip install -r requirements.txt pyinstaller
if errorlevel 1 goto fail
".venv\Scripts\python.exe" -m PyInstaller --noconfirm --clean --onedir --name worker --collect-all windows_capture --collect-all onnxruntime engine.py
if errorlevel 1 goto fail
copy /y catalog.json dist\worker\ >nul
if errorlevel 1 goto fail
copy /y CEX_DB_Final_v1.0.zip dist\worker\ >nul
if errorlevel 1 goto fail
xcopy thumbs dist\worker\thumbs\ /E /I /Y >nul
if errorlevel 1 goto fail
".venv\Scripts\python.exe" fetch_models.py
if errorlevel 1 goto fail
".venv\Scripts\python.exe" -c "import shutil; shutil.make_archive('payload','zip','dist/worker')"
if errorlevel 1 goto fail
powershell -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $base='https://raw.githubusercontent.com/orioncactus/pretendard/v1.3.9/'; Invoke-WebRequest -UseBasicParsing ($base+'packages/pretendard/dist/public/static/alternative/Pretendard-SemiBold.ttf') -OutFile Pretendard-SemiBold.ttf; Invoke-WebRequest -UseBasicParsing ($base+'LICENSE') -OutFile Pretendard-LICENSE.txt"
if errorlevel 1 goto fail
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /codepage:65001 /target:winexe /win32manifest:CUCKOO.manifest /platform:anycpu /win32icon:CEX.ico /out:CUCKOO.exe /resource:payload.zip,CEX.payload.zip /resource:Pretendard-SemiBold.ttf,CUCKOO.Pretendard.ttf /resource:Pretendard-LICENSE.txt,CUCKOO.Pretendard.LICENSE /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll CEX.cs
if errorlevel 1 goto fail
echo Build complete. Copy CUCKOO.exe alone to a new folder and run.
pause
exit /b 0
:fail
echo Packaging failed. Send the error shown above.
pause
exit /b 1
