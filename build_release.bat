@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File "installer\build-release.ps1"
if errorlevel 1 (
    echo Release build failed. No new version folder was published. Check the error above.
    pause
    exit /b 1
)
echo Release build complete: release-output\vVERSION (see exact folder above)
pause
