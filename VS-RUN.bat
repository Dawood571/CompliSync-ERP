@echo off
title FBR - Stop then Run (for Visual Studio users)
cd /d "%~dp0"
echo Stopping old server on port 5000...
taskkill /IM FbrInvoicing.exe /F >nul 2>&1
for /f "tokens=5" %%a in ('netstat -ano ^| findstr ":5000" ^| findstr "LISTENING"') do taskkill /PID %%a /F >nul 2>&1
timeout /t 2 /nobreak >nul
echo.
echo Opening Visual Studio solution...
start "" "%~dp0FbrInvoicing.sln"
echo.
echo In Visual Studio:
echo   1) Wait for solution to load
echo   2) Toolbar: profile = FbrInvoicing (NOT IIS Express)
echo   3) Press F5 — wait for "SERVER IS READY" in Output window
echo   4) Open browser: http://localhost:5000
echo      (Do NOT use https — only http)
echo.
pause
