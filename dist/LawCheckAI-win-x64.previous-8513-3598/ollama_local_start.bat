@echo off
setlocal
where ollama >nul 2>&1 || (echo Install Ollama first: https://ollama.com/download/windows & pause & exit /b 1)
echo Close the existing Ollama tray app completely before starting this script.
echo This server runs in local-only mode. Keep this window open.
echo In another CMD window, run: ollama pull qwen2.5:7b
set "OLLAMA_NO_CLOUD=1"
set "OLLAMA_HOST=127.0.0.1:11434"
ollama serve
if errorlevel 1 echo Ollama failed. Check whether another server is already running.
pause
