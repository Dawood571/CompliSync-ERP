Set-Location $PSScriptRoot
& "$PSScriptRoot\STOP-SERVER.ps1"
Write-Host ""
Write-Host "FBR Invoicing - Starting..." -ForegroundColor Cyan
Write-Host "Open browser: http://localhost:5000" -ForegroundColor Green
Write-Host ""
dotnet run --urls "http://localhost:5000"
