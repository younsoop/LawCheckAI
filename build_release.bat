@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "installer\build-release.ps1"
if errorlevel 1 (
    echo Release build failed. Existing files may be from earlier versions.
    pause
    exit /b 1
)
echo Release build complete: dist\release
pause
