param(
    [Parameter(Mandatory = $true)]
    [string]$DiagnosticsPath,
    [string]$WiringDiagramsPath,
    [switch]$WithGui,
    [switch]$Launch,
    [switch]$ManualsOnly
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$source = (Resolve-Path -LiteralPath $DiagnosticsPath).Path
$scratch = Join-Path $repo ('.layout-test\' + [Guid]::NewGuid().ToString('N'))
$diagRelative = 'VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics'
$diag = Join-Path $scratch $diagRelative
New-Item -ItemType Directory -Path $diag -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $scratch 'VIDA\System\Log\Diagnostics') -Force | Out-Null
if ($WiringDiagramsPath) {
    # The wiring tab reads these large static PDF/HTML resources without changing them.
    $wiring = (Resolve-Path -LiteralPath $WiringDiagramsPath).Path
    New-Item -ItemType Junction -Path (Join-Path (Split-Path $diag) 'wiring_diagrams') -Target $wiring | Out-Null
}

# Copy references/resources, never the running executable or its browser profile.
Get-ChildItem -LiteralPath $source -File | Where-Object {
    $_.Extension -in '.dll', '.xml', '.ico'
} | Copy-Item -Destination $diag
Get-ChildItem -LiteralPath $source -Directory | Where-Object {
    $_.Name -eq 'res' -or $_.Name -match '^[a-z]{2}-[A-Z]{2}$'
} | Copy-Item -Destination $diag -Recurse

$references = @(
    'UI.dll', 'Core.dll', 'Workflow.dll', 'Util.dll', 'ValueObjects.dll',
    'DummyIsoView.dll', 'GuiComponents.dll', 'ProgressHandler.dll',
    'Microsoft.Web.WebView2.WinForms.dll', 'Microsoft.Web.WebView2.Core.dll',
    'BizServices.Scripting.dll', 'AppServices.Scripting.dll',
    'AppServices.WorkshopSession.dll', 'AppServices.EcuDataResolver.dll',
    'BizServices.CarCom.DB.dll', 'BizServices.CarCom.VehicleServices.dll',
    'AppServices.VehicleAccess.dll', 'BizServices.VehicleCommProvider.dll', 'VehCom2.dll'
) | ForEach-Object { '/r:' + (Join-Path $diag $_) }
$references += @(
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.DataVisualization.dll', '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll', '/r:System.Data.dll', '/r:System.Web.Extensions.dll'
)
$sources = @((Join-Path $repo 'src\Program.cs'))
foreach ($folder in @('Core', 'Hardware', 'Diagnostics', 'Documents', 'Tabs', 'Testing')) {
    $sources += Get-ChildItem (Join-Path $repo "src\$folder\*.cs") | ForEach-Object { $_.FullName }
}
$launcher = Join-Path $diag 'VidaLauncher.exe'
& $csc /nologo /platform:x86 /target:exe "/out:$launcher" @references @sources | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed.' }

# Exercise the real identity change and manuals tab without a vehicle or IPC.
if ($ManualsOnly) {
    $manualTest = Join-Path $diag 'ManualSmoke.exe'
    & $csc /nologo /platform:x86 /target:exe /main:ManualSmoke `
        "/out:$manualTest" @references @sources (Join-Path $repo 'tests\ManualSmoke.cs') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Manuals test compilation failed.' }
    & $manualTest | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Manuals GUI test failed.' }
    return
}

$unitTests = Join-Path $scratch 'WindowLayoutTests.exe'
& $csc /nologo /langversion:4 /platform:x86 /target:exe "/out:$unitTests" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    (Join-Path $repo 'src\Core\WindowLayout.cs') (Join-Path $repo 'tests\WindowLayoutTests.cs') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Layout test compilation failed.' }
& $unitTests | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Layout tests failed.' }

if ($WithGui) {
    $smokeTest = Join-Path $diag 'LayoutSmokeTest.exe'
    & $csc /nologo /platform:x86 /target:exe /main:LayoutSmokeTest `
        "/out:$smokeTest" @references @sources (Join-Path $repo 'tests\LayoutSmokeTest.cs') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'GUI test compilation failed.' }
    & $smokeTest | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'GUI layout tests failed.' }
}

Write-Host "Isolated launcher: $launcher"
Write-Host 'Run with --mock --no-ipc to leave the live instance and its MCP connection alone.'
if ($Launch) {
    $process = Start-Process -FilePath $launcher -WorkingDirectory $diag -ArgumentList '--mock', '--no-ipc' -PassThru
    Write-Host "Started isolated mock instance (PID $($process.Id))."
}
$launcher
