@echo off
cd /d "%~dp0"
start "" "%~dp0FbrInvoicing.sln"
echo.
echo Visual Studio opened.
echo 1) Wait for solution to load
echo 2) Toolbar: select profile "FbrInvoicing" (NOT IIS Express)
echo 3) Press F5 (green button)
echo 4) Browser: http://localhost:5000
echo.
pause
