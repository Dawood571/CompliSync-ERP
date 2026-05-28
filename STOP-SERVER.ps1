# Stops FbrInvoicing / port 5000 so Visual Studio can rebuild FbrInvoicing.exe
$ErrorActionPreference = 'SilentlyContinue'

function Stop-ByName([string]$name) {
    Get-Process -Name $name -ErrorAction SilentlyContinue | ForEach-Object {
        Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
    }
}

# 1. Kill FbrInvoicing processes by name
Stop-ByName 'FbrInvoicing'

# 2. Use taskkill to kill the executable immediately (extremely reliable on Windows)
taskkill /IM FbrInvoicing.exe /F 2>$null

# 3. If there is a process listening on port 5000, find its PID and kill it
# Using netstat -ano is much faster and more reliable than Get-NetTCPConnection which can block or fail in MSBuild
$netstat = netstat -ano | Select-String ':5000\s+'
foreach ($line in $netstat) {
    if ($line -match '(?:\s+(\d+)\s*)$') {
        $pidToKill = $Matches[1].Trim()
        if ($pidToKill -ne '0') {
            Stop-Process -Id $pidToKill -Force -ErrorAction SilentlyContinue
            taskkill /PID $pidToKill /F 2>$null
        }
    }
}

# 4. Do a quick check to see if the file is unlocked. Max 3 iterations (1 second) to prevent MSBuild timeout!
$exe = Join-Path $PSScriptRoot 'bin\Debug\net9.0\FbrInvoicing.exe'
if (Test-Path $exe) {
    for ($j = 0; $j -lt 3; $j++) {
        try {
            $fs = [System.IO.File]::Open($exe, 'Open', 'Read', 'None')
            $fs.Close()
            break
        } catch {
            Stop-ByName 'FbrInvoicing'
            taskkill /IM FbrInvoicing.exe /F 2>$null
            Start-Sleep -Milliseconds 300
        }
    }
}

exit 0
