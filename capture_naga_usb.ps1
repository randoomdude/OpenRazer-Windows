param(
    [ValidateSet('probe', 'acceleration-level', 'smart-reel-level', 'wheel-cycle', 'reconnect')]
    [string]$Action = 'probe',

    [ValidateRange(10, 180)]
    [int]$Seconds = 30,

    [ValidateSet('wired', 'receiver')]
    [string]$Connection,

    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'naga-captures'),

    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$RunId,

    [string]$PythonExecutable = 'python.exe',

    [switch]$RestartReceiver
)

$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Open PowerShell as administrator and run this script again.'
}
if ($Action -eq 'probe') {
    $python = (Get-Command $PythonExecutable -CommandType Application).Source
    $probeArgs = @('-B', (Join-Path $PSScriptRoot 'naga_gui_backend.py'), 'status')
    if ($Connection) {
        $probeArgs += @('--connection', $Connection)
    }
}
if ($RestartReceiver) {
    if ($Action -ne 'reconnect' -or $Connection -ne 'receiver') {
        throw 'Use -RestartReceiver only with -Action reconnect -Connection receiver.'
    }
    $receivers = @(Get-PnpDevice -PresentOnly -Class USB |
        Where-Object InstanceId -match '^USB\\VID_1532&PID_00E8\\')
    if ($receivers.Count -ne 1) {
        throw 'Exactly one Naga V3 Pro receiver must be connected for the Windows device restart.'
    }
    $receiverId = $receivers[0].InstanceId
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$runSuffix = if ($RunId) { "-$RunId" } else { '' }
$base = Join-Path $OutputDirectory "naga-$Action-$stamp$runSuffix"
$trace = "$base.etl"
$markers = "$base.txt"
$stopFile = if ($RunId) { Join-Path $OutputDirectory "$RunId.stop" }
$suffix = [guid]::NewGuid().ToString('N').Substring(0, 10)
$session = "NagaUsb$suffix"
$providerFile = Join-Path ([IO.Path]::GetTempPath()) "$session.txt"

function Write-Marker([string]$Message) {
    $line = '{0} {1}' -f (Get-Date -Format 'yyyy-MM-ddTHH:mm:ss.fffK'), $Message
    Add-Content -LiteralPath $markers -Value $line -Encoding UTF8
    Write-Host $line
}

# UCX and xHCI capture the USB 3 host stack. Hub rundown identifies the attached
# device. USBPORT covers Windows systems with a separate USB 2 host controller.
@(
    '{36DA592D-E43A-4E28-AF6F-4BC57C5A11E8} 0x8100 4'
    '{30E1D284-5D88-459C-83FD-6345B39B19EC} 0x8100 4'
    '{AC52AD17-CC01-4F85-8DF5-4DCE4333C99B} 0x8001 4'
    '{C88A4EF5-D048-4013-9408-E04B7DB2814A} 0xFFFFFFFFFFFFFFFF 4'
) | Set-Content -LiteralPath $providerFile -Encoding ASCII

$running = $false
$captureFailure = $null
try {
    Write-Marker "Starting $Action capture."
    & logman.exe start $session -ets -pf $providerFile -o $trace -bs 64 -nb 32 128 -f bincirc -max 64
    if ($LASTEXITCODE -ne 0) {
        throw 'Windows could not start the USB trace.'
    }
    $running = $true
    Write-Marker "Started $Action"

    if ($Action -eq 'probe') {
        Write-Marker 'Sending known wheel and profile reads with the Windows probe.'
        $probeOutput = & $python @probeArgs
        $probeExit = $LASTEXITCODE
        Add-Content -LiteralPath $markers -Value $probeOutput -Encoding UTF8
        $probeOutput | Write-Host
        if ($probeExit -ne 0) {
            throw 'The calibration probe failed. Wake the mouse and check the selected connection.'
        }
        $probeReply = $probeOutput | ConvertFrom-Json
        if ($probeReply.Error) {
            throw ('The calibration probe failed. ' + $probeReply.Error)
        }
        Start-Sleep -Seconds 1
    } else {
        $instructions = @{
            'acceleration-level' = 'In Synapse, move only the enabled acceleration slider one stop, wait two seconds, then return it to its starting level.'
            'smart-reel-level' = 'In Synapse, move only the enabled Smart-Reel slider one stop, wait two seconds, then return it to its starting level.'
            'wheel-cycle' = 'In Synapse, toggle one inactive wheel mode in the wheel button cycle, wait two seconds, then restore it.'
            'reconnect' = 'With Synapse open, connect or reconnect the mouse by USB during the trace.'
        }
        $wait = [Diagnostics.Stopwatch]::StartNew()
        if ($RestartReceiver) {
            Write-Marker "$Seconds seconds. Windows will restart the Naga receiver during this capture."
            Start-Sleep -Seconds 2
            Write-Marker 'Requesting a Windows device restart for receiver VID_1532 PID_00E8.'
            $restartOutput = & pnputil.exe /restart-device $receiverId
            $restartExit = $LASTEXITCODE
            Add-Content -LiteralPath $markers -Value $restartOutput -Encoding UTF8
            Write-Marker "Windows device restart exit code $restartExit."
            if ($restartExit -ne 0) {
                throw 'Windows did not complete the receiver restart.'
            }
        } else {
            Write-Marker "$Seconds seconds. $($instructions[$Action])"
        }
        while ($wait.Elapsed.TotalSeconds -lt $Seconds) {
            if ($stopFile -and (Test-Path -LiteralPath $stopFile -PathType Leaf)) {
                break
            }
            Start-Sleep -Milliseconds 250
        }
    }
} catch {
    $captureFailure = $_.Exception.Message
    throw
} finally {
    try {
        if ($running) {
            & logman.exe stop $session -ets
            if ($LASTEXITCODE -ne 0) {
                Write-Warning "Windows did not confirm that $session stopped."
                $captureFailure = "Windows did not confirm that $session stopped."
            } else {
                Write-Marker 'Stopped capture.'
            }
        }
        if ($captureFailure) {
            Write-Marker $captureFailure
        }
    } finally {
        Remove-Item -LiteralPath $providerFile -ErrorAction SilentlyContinue
    }
}

if (-not (Test-Path -LiteralPath $trace -PathType Leaf)) {
    throw "Windows did not create $trace."
}
if ($captureFailure) {
    throw $captureFailure
}
Write-Host "Trace saved to $trace"
