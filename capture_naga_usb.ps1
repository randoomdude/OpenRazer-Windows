param(
    [ValidateRange(5, 45)]
    [int]$Seconds = 20
)

$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run this script from an Administrator PowerShell window to start USB tracing.'
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$session = 'NagaUsb' + [guid]::NewGuid().ToString('N').Substring(0, 10)
$tracePath = Join-Path $PSScriptRoot "naga-usb-$stamp.etl"

Write-Host "Capturing USB traffic for $Seconds seconds. Use the mouse to change one Synapse wheel control, then restore it."
Write-Host 'Keep the capture focused by leaving other USB devices idle.'

# UCX FullDataBusTrace and Rundown. Use a short capture and bounded trace file.
logman start $session -ets -p Microsoft-Windows-USB-UCX 0x8100 4 -o $tracePath -bs 64 -nb 8 64 -f bincirc -max 32
if ($LASTEXITCODE -ne 0) {
    throw 'Windows could not start the USB trace.'
}

try {
    Start-Sleep -Seconds $Seconds
} finally {
    logman stop $session -ets
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Windows did not confirm the trace stopped. Session name: $session"
    }
}
if (Test-Path -LiteralPath $tracePath) {
    Write-Host "Trace saved to $tracePath"
} else {
    throw "Windows did not produce $tracePath."
}
