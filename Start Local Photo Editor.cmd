@echo off
setlocal
cd /d "%~dp0"
where node >nul 2>nul
if errorlevel 1 (
  echo Node.js is needed to start the local editor server.
  echo Install Node.js, then double-click this file again.
  pause
  exit /b 1
)
node local-photo-editor-server.js
pause
