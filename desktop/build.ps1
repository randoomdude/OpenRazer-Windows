param(
    [string]$Destination = (Join-Path $PSScriptRoot 'bin'),
    [string]$PythonArchive
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $framework 'WPF'
$compiler = Join-Path $framework 'csc.exe'
$destinationPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
New-Item -ItemType Directory -Path $destinationPath -Force | Out-Null
$exe = Join-Path $destinationPath 'NagaDesk.exe'
$references = @(
    (Join-Path $wpf 'PresentationCore.dll')
    (Join-Path $wpf 'PresentationFramework.dll')
    (Join-Path $wpf 'WindowsBase.dll')
    (Join-Path $framework 'System.Xaml.dll')
    (Join-Path $framework 'System.Web.Extensions.dll')
    (Join-Path $framework 'System.Windows.Forms.dll')
    (Join-Path $framework 'System.Drawing.dll')
) | ForEach-Object { "/reference:$_" }

$options = @(
    '/nologo'
    '/target:winexe'
    '/platform:x64'
    '/optimize+'
    '/codepage:65001'
    "/out:$exe"
    "/resource:$(Join-Path $PSScriptRoot 'NagaDesk.xaml'),NagaDesk.xaml"
    (Join-Path $PSScriptRoot 'NagaDesk.cs')
    (Join-Path $PSScriptRoot 'ButtonCodec.cs')
    (Join-Path $PSScriptRoot 'RawMouse.cs')
    (Join-Path $PSScriptRoot 'ReconnectTest.cs')
    (Join-Path $PSScriptRoot 'WheelMeasurement.cs')
    (Join-Path $PSScriptRoot 'ScrollEngine.cs')
    (Join-Path $PSScriptRoot 'TrayHelper.cs')
)
& $compiler @options @references
if ($LASTEXITCODE -ne 0) {
    throw 'The desktop application did not compile.'
}

foreach ($file in 'naga_scroll_probe.py', 'naga_gui_backend.py', 'naga_performance.py', 'naga_buttons.py', 'capture_naga_usb.ps1') {
    Copy-Item -LiteralPath (Join-Path $repo $file) -Destination $destinationPath -Force
}

if ($PythonArchive) {
    $runtime = Join-Path $destinationPath 'runtime'
    Expand-Archive -LiteralPath $PythonArchive -DestinationPath $runtime -Force
    $pythonPath = @(Get-ChildItem -LiteralPath $runtime -Filter 'python*._pth' -File)
    if ($pythonPath.Count -ne 1 -or -not (Test-Path -LiteralPath (Join-Path $runtime 'python.exe') -PathType Leaf)) {
        throw 'Use a Windows x64 CPython embeddable distribution ZIP.'
    }
    # The GUI Python modules are alongside the executable, one level above runtime.
    if ('..' -notin (Get-Content -LiteralPath $pythonPath[0].FullName)) {
        Add-Content -LiteralPath $pythonPath[0].FullName -Value '..' -Encoding ASCII
    }
}
Write-Host "Built $exe"
