@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>&1 || (echo Install .NET 8 SDK first. & pause & exit /b 1)
set "FINAL=dist\LawCheckAI-win-x64"
set "STAGE=dist\LawCheckAI-win-x64.build-%RANDOM%-%RANDOM%"
set "BACKUP=dist\LawCheckAI-win-x64.previous-%RANDOM%-%RANDOM%"
set "TESTSTAGE=dist\LawCheckAI.Tests.build-%RANDOM%-%RANDOM%"
echo [1/3] Building and running unit tests (DLL)...
dotnet build "tests\LawCheckAI.Tests\LawCheckAI.Tests.csproj" -c Release -o "%TESTSTAGE%" -p:UseAppHost=false
if errorlevel 1 goto fail
dotnet "%TESTSTAGE%\LawCheckAI.Tests.dll"
if errorlevel 1 goto fail
rmdir /s /q "%TESTSTAGE%" >nul 2>&1
echo [2/3] Publishing Windows x64 to a staging folder...
dotnet publish "src\LawCheckAI\LawCheckAI.csproj" -c Release -r win-x64 --self-contained true -o "%STAGE%" -p:PublishSingleFile=false -p:UseAppHost=true
if errorlevel 1 goto fail
echo [3/3] Checking and replacing the installed build...
if not exist "%STAGE%\LawCheckAI.exe" goto fail
if not exist "%STAGE%\www\index.html" goto fail
if exist "%FINAL%" (
    move "%FINAL%" "%BACKUP%" >nul
    if errorlevel 1 goto locked
)
move "%STAGE%" "%FINAL%" >nul
if errorlevel 1 (
    if exist "%BACKUP%" move "%BACKUP%" "%FINAL%" >nul
    goto fail
)
echo Build complete: "%CD%\%FINAL%\LawCheckAI.exe"
echo Expected window title: LawCheck AI 0.5.13
echo If the old version is still running, exit it from the system tray first.
pause
exit /b 0
:locked
echo Please fully exit LawCheck AI from the system tray before rebuilding.
:fail
echo Build failed. The previous EXE, if present, is NOT the new build.
echo Fix the error above and run build.bat again.
pause
exit /b 1
