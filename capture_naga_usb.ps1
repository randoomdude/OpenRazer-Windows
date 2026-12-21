param(
    [ValidateSet('probe', 'acceleration-level', 'smart-reel-level', 'wheel-cycle', 'reconnect', 'synapse-startup', 'wheel', 'custom')]
    [string]$Action = 'probe',

    [ValidateRange(1, 180)]
    [int]$Seconds = 30,

    [ValidateSet('wired', 'receiver')]
    [string]$Connection,

    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'naga-captures'),

    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$RunId,

    [string]$PythonExecutable = 'python.exe',

    [switch]$RestartReceiver,

    [ValidateSet('etl', 'usbpcap')]
    [string]$Backend = 'etl',

    [ValidatePattern('^\\\\\.\\USBPcap[0-9]+$')]
    [string]$USBPcapFilter,

    [switch]$ListUSBPcap,

    [string]$StopFile
)

$ErrorActionPreference = 'Stop'
$usbPcapExe = 'C:\Program Files\USBPcap\USBPcapCMD.exe'
if ($ListUSBPcap -or $Backend -eq 'usbpcap') {
    if (-not (Test-Path -LiteralPath $usbPcapExe -PathType Leaf)) {
        throw "USBPcapCMD was not found at $usbPcapExe."
    }
    if ($ListUSBPcap) {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $usbPcapExe
        $psi.Arguments = '--extcap-interfaces'
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.UseShellExecute = $false
        $proc = [System.Diagnostics.Process]::Start($psi)
        $stdout = $proc.StandardOutput.ReadToEnd()
        $stderr = $proc.StandardError.ReadToEnd()
        $proc.WaitForExit()
        $filters = @($stdout -split '\r?\n' | Where-Object { $_ })
        $filters | Write-Host
        if ($stderr) { $stderr | Write-Host }
        Write-Host 'Pass the filter path for the Naga root hub to -USBPcapFilter. Run USBPcapCMD without arguments to see attached devices and press q to quit.'
        if (-not ($filters -match 'interface .*value=')) {
            Write-Host 'No filter was listed. Try an administrator shell and check whether Windows was restarted after USBPcap installation.'
        }
        return
    }
    if (-not $USBPcapFilter) {
        throw 'Use -ListUSBPcap to choose a filter, then pass -USBPcapFilter.'
    }
} elseif ($Seconds -lt 10) {
    throw 'ETL captures require at least 10 seconds.'
} elseif ($Action -in 'synapse-startup', 'wheel', 'custom') {
    throw "Use -Backend usbpcap with -Action $Action."
}
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Open PowerShell as administrator and run this script again.'
}
if ($Action -eq 'probe' -or $Backend -eq 'usbpcap') {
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
if (-not $StopFile -and $RunId) { $StopFile = Join-Path $OutputDirectory "$RunId.stop" }
$suffix = [guid]::NewGuid().ToString('N').Substring(0, 10)
$session = "NagaUsb$suffix"
$providerFile = Join-Path ([IO.Path]::GetTempPath()) "$session.txt"

function Write-Marker([string]$Message) {
    $time = if ($Backend -eq 'usbpcap') {
        [DateTimeOffset]::UtcNow.ToString('o')
    } else {
        Get-Date -Format 'yyyy-MM-ddTHH:mm:ss.fffK'
    }
    $line = '{0} {1}' -f $time, $Message
    Add-Content -LiteralPath $markers -Value $line -Encoding UTF8
    Write-Host $line
}

function Invoke-CalibrationProbe {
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
}

function Invoke-ReceiverRestart {
    Start-Sleep -Seconds 2
    Write-Marker 'Requesting a Windows device restart for receiver VID_1532 PID_00E8.'
    $restartOutput = & pnputil.exe /restart-device $receiverId
    $restartExit = $LASTEXITCODE
    Add-Content -LiteralPath $markers -Value $restartOutput -Encoding UTF8
    Write-Marker "Windows device restart exit code $restartExit."
    if ($restartExit -ne 0) {
        throw 'Windows did not complete the receiver restart.'
    }
}

$instructions = @{
    'acceleration-level' = 'In Synapse, move only the enabled acceleration slider one stop, wait two seconds, then return it to its starting level.'
    'smart-reel-level' = 'In Synapse, move only the enabled Smart-Reel slider one stop, wait two seconds, then return it to its starting level.'
    'wheel-cycle' = 'In Synapse, toggle one inactive wheel mode in the wheel button cycle, wait two seconds, then restore it.'
    'reconnect' = 'With Synapse open, connect or reconnect the mouse by USB during the trace.'
}

if ($Backend -eq 'usbpcap') {
    $pcapPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath("$base.pcap")
    # USBPcap reads a console key event to stop. Give it a private, hidden
    # console so the stop request never enters the operator's console.
    $captureLauncher = @'
import os
import subprocess
import sys

environment = dict(os.environ, NAGA_PCAP_EXE=sys.argv[1], NAGA_PCAP_FILTER=sys.argv[2],
                   NAGA_PCAP_FILE=sys.argv[3])
command = (r'cmd.exe /d /v:off /c start "" /b /wait "%NAGA_PCAP_EXE%" '
           r'-d "%NAGA_PCAP_FILTER%" -A --inject-descriptors -b 16777216 -s 65535 '
           r'-o "%NAGA_PCAP_FILE%"')
startup = subprocess.STARTUPINFO()
startup.dwFlags = subprocess.STARTF_USESHOWWINDOW
startup.wShowWindow = subprocess.SW_HIDE
process = subprocess.Popen(command, env=environment, creationflags=subprocess.CREATE_NEW_CONSOLE,
                           startupinfo=startup)
print(process.pid)
'@
    $captureStopper = @'
import ctypes as c
from ctypes import wintypes as w
import sys

class KeyRecord(c.Structure):
    _fields_ = [('down', w.BOOL), ('repeat', w.WORD), ('key', w.WORD),
                ('scan', w.WORD), ('char', w.WCHAR), ('controls', w.DWORD)]

class InputRecord(c.Structure):
    _fields_ = [('kind', w.WORD), ('key', KeyRecord)]

kernel = c.WinDLL('kernel32', use_last_error=True)
kernel.CreateFileW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID, w.DWORD, w.DWORD, w.HANDLE]
kernel.CreateFileW.restype = w.HANDLE
kernel.CloseHandle.argtypes = [w.HANDLE]
kernel.WriteConsoleInputW.argtypes = [w.HANDLE, c.POINTER(InputRecord), w.DWORD, c.POINTER(w.DWORD)]
kernel.FreeConsole()
if not kernel.AttachConsole(int(sys.argv[1])):
    raise c.WinError(c.get_last_error())
console = kernel.CreateFileW('CONIN$', 0xC0000000, 3, None, 3, 0, None)
if console == w.HANDLE(-1).value:
    raise c.WinError(c.get_last_error())
try:
    event = InputRecord(1, KeyRecord(True, 1, 0x51, 0, 'q', 0))
    written = w.DWORD()
    if not kernel.WriteConsoleInputW(console, c.byref(event), 1, c.byref(written)):
        raise c.WinError(c.get_last_error())
finally:
    kernel.CloseHandle(console)
'@
    Write-Marker "Starting $Action capture on $USBPcapFilter."
    $capturePid = $captureLauncher | & $python -B - $usbPcapExe $USBPcapFilter $pcapPath
    if ($LASTEXITCODE -ne 0 -or -not $capturePid) {
        throw 'Could not launch USBPcap.'
    }
    $captureProcess = Get-Process -Id ([int]$capturePid) -ErrorAction SilentlyContinue
    try {
        if ($captureProcess) {
            [void]$captureProcess.Handle
        }
        $ready = [Diagnostics.Stopwatch]::StartNew()
        do {
            if (-not $captureProcess -or $captureProcess.HasExited) {
                throw 'USBPcap exited before the capture was ready. Verify the selected filter.'
            }
            $file = Get-Item -LiteralPath $pcapPath -ErrorAction SilentlyContinue
            if ($file -and $file.Length -ge 24) { break }
            if ($ready.Elapsed.TotalSeconds -ge 15) {
                throw 'USBPcap did not write a capture header within 15 seconds.'
            }
            Start-Sleep -Milliseconds 100
        } while ($true)
        Write-Marker "Started $Action (USBPcap ready)."
        $wait = [Diagnostics.Stopwatch]::StartNew()
        switch ($Action) {
            'probe' { Invoke-CalibrationProbe }
            'reconnect' {
                if ($RestartReceiver) { Invoke-ReceiverRestart }
                else { Write-Marker 'Reconnect the mouse or receiver during the capture.' }
            }
            'synapse-startup' { Write-Marker 'Start Synapse during the capture.' }
            'wheel' { Write-Marker 'Exercise the wheel or change the wheel setting being audited.' }
            'custom' { Write-Marker 'Perform the custom capture action.' }
            default { Write-Marker $instructions[$Action] }
        }
        while ($wait.Elapsed.TotalSeconds -lt $Seconds) {
            if ($captureProcess.HasExited) { throw 'USBPcap exited during the capture.' }
            if ($StopFile -and (Test-Path -LiteralPath $StopFile -PathType Leaf)) { break }
            Start-Sleep -Milliseconds 250
        }
    } catch {
        Write-Marker $_.Exception.Message
        throw
    } finally {
        if ($captureProcess -and -not $captureProcess.HasExited) {
            $captureStopper | & $python -B - $capturePid
            if ($LASTEXITCODE -ne 0 -or -not $captureProcess.WaitForExit(10000)) {
                Write-Marker 'USBPcap did not stop gracefully. Terminating the capture process tree.'
                & taskkill.exe /PID $capturePid /T /F | Out-Host
                throw 'USBPcap did not confirm a graceful stop.'
            }
            if ($captureProcess.ExitCode -ne 0) {
                throw "USBPcap exited with code $($captureProcess.ExitCode)."
            }
            Write-Marker 'Stopped capture.'
        }
    }
    Write-Host "Trace saved to $pcapPath"
    return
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
        Invoke-CalibrationProbe
        Start-Sleep -Seconds 1
    } else {
        $wait = [Diagnostics.Stopwatch]::StartNew()
        if ($RestartReceiver) {
            Write-Marker "$Seconds seconds. Windows will restart the Naga receiver during this capture."
            Invoke-ReceiverRestart
        } else {
            Write-Marker "$Seconds seconds. $($instructions[$Action])"
        }
        while ($wait.Elapsed.TotalSeconds -lt $Seconds) {
            if ($StopFile -and (Test-Path -LiteralPath $StopFile -PathType Leaf)) {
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
