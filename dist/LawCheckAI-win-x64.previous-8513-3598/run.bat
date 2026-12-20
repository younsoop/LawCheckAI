@echo off
cd /d "%~dp0"
if exist "dist\LawCheckAI-win-x64\LawCheckAI.exe" (start "" "dist\LawCheckAI-win-x64\LawCheckAI.exe" & exit /b 0)
echo Build first with build.bat
pause
