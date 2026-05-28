@echo off
title Stop FBR Server
cd /d "%~dp0"
echo Stopping FbrInvoicing and freeing port 5000...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-server.ps1"
echo Done. You can press F5 in Visual Studio or run RUN.bat now.
pause
