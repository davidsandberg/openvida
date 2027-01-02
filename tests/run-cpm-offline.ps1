$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$diag = Join-Path $root 'VIDA\jboss\standalone\deployments\VidaEar.ear\VidaWeb.war\Diagnostics'
if (!(Test-Path "$diag\BizServices.CarCom.DB.DLL")) { throw 'Missing VIDA diagnostic references.' }
$dir = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString("N"))
New-Item $dir -ItemType Directory -Force | Out-Null
try {
    # Fresh process, local copies only. Never load a launcher, adapter driver or adapter settings.
    Get-ChildItem $diag -File -Filter '*.dll' | Where-Object {
        $_.BaseName -match '^(AppServices\.|BizServices\.|Core$|Workflow$|Util$|ValueObjects$|VehCom2$|ProgressHandler$|ResourceManager$|ICSharpCode\.)'
    } | Copy-Item -Destination $dir
    Copy-Item "$diag\components.config.xml" -Destination $dir
    '<configuration><appSettings><add key="UseLocalDatabase" value="false" /><add key="UseClientSettings" value="false" /></appSettings></configuration>' | Set-Content "$dir\diagnostic.config.xml" -Encoding ASCII
    Push-Location $dir
    try {
        $refs = Get-ChildItem *.dll | ForEach-Object { "/r:$($_.Name)" }
        & "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /platform:x86 /out:CpmOffline.exe @refs `
            "$PSScriptRoot\CpmOffline.cs" "$PSScriptRoot\CpmReadoutTests.cs" "$root\src\Diagnostics\CpmIdentification.cs" "$root\src\Core\VehicleIdentity.cs"
        if ($LASTEXITCODE) { throw 'CPM test compilation failed.' }
        & .\CpmOffline.exe
        if ($LASTEXITCODE) { throw 'CPM offline test failed.' }
    } finally { Pop-Location }
} finally {
    # Delete only the flat set of test files in this invocation's fresh directory.
    Get-ChildItem -LiteralPath $dir -File | Remove-Item -Force
    [IO.Directory]::Delete($dir, $false)
}
