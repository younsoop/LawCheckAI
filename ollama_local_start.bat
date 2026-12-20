@echo off
setlocal
set "SCRIPT=%~dp0Repair-LocalAI.ps1"
if not exist "%SCRIPT%" set "SCRIPT=%~dp0installer\Repair-LocalAI.ps1"
if not exist "%SCRIPT%" (echo Repair script not found. Install the latest LawCheck AI. & pause & exit /b 1)
echo This repair can install Ollama and qwen2.5:7b (about 4.7GB).
echo This sets user OLLAMA_NO_CLOUD=1 and OLLAMA_HOST=127.0.0.1:11434.
choice /M "Continue"
if errorlevel 2 exit /b 0
powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%SCRIPT%" -Interactive
exit /b %ERRORLEVEL%
