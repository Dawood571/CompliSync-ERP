@echo off
title FBR - One click start
cd /d "%~dp0"
echo Stopping any old server on port 5000...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-server.ps1"
echo.
echo Starting app — browser will open when server is ready...
echo.
dotnet run
pause
