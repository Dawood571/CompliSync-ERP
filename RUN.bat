@echo off
title FBR Invoicing - Server
cd /d "%~dp0"
taskkill /IM FbrInvoicing.exe /F >nul 2>&1
for /f "tokens=5" %%a in ('netstat -ano ^| findstr ":5000" ^| findstr "LISTENING"') do taskkill /PID %%a /F >nul 2>&1
timeout /t 2 /nobreak >nul
echo.
echo ========================================
echo   FBR Digital Invoicing
echo   .NET 9 - Starting server...
echo   Browser opens when SERVER IS READY
echo ========================================
echo.
dotnet --version
echo.
dotnet run
pause
