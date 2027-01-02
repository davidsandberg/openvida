# Read-only integration test against English VIDA 2014D. No launcher or car required.
$ErrorActionPreference = 'Stop'
$bridge = Split-Path $PSScriptRoot
$repo = Split-Path (Split-Path $bridge)
$name = 'OpenVidaManuals_' + [guid]::NewGuid().ToString('N')
$temp = Join-Path $env:TEMP $name
$exe = Join-Path $temp 'VidaMcp.exe'
$source = Join-Path $temp 'VidaMcp.cs'
$search = 'search_repair_manual'
$get = 'get_repair_document'

function Check($condition, $message) {
    if (!$condition) { throw $message }
}

function Invoke-ManualTool($tool, $arguments, $status = $null, [switch]$ExpectError) {
    $request = @{jsonrpc='2.0'; id=1; method='tools/call'; params=@{name=$tool; arguments=$arguments}}
    $pipe = $null
    try {
        if ($status) {
            $pipe = [IO.Pipes.NamedPipeServerStream]::new($name, 'InOut', 1, 'Byte', 'Asynchronous')
            $pending = $pipe.WaitForConnectionAsync()
        }
        $client.StandardInput.WriteLine(($request | ConvertTo-Json -Compress -Depth 6))
        if ($pipe) {
            Check ($pending.Wait(5000)) 'No status request'
            $reader = [IO.StreamReader]::new($pipe)
            $writer = [IO.StreamWriter]::new($pipe, [Text.UTF8Encoding]::new($false))
            $line = $reader.ReadLineAsync()
            Check ($line.Wait(5000) -and ($line.Result | ConvertFrom-Json).action -eq 'get_status') 'Unexpected IPC action'
            if ($status -eq 'stalled') { Start-Sleep -Milliseconds 2000 }
            else { $writer.WriteLine(($status | ConvertTo-Json -Compress)) }
            if ($status -ne 'stalled') { $writer.Flush() }
        }
        $read = $client.StandardOutput.ReadLineAsync()
        Check ($read.Wait(60000)) 'MCP request timed out'
        $response = ($read.Result | ConvertFrom-Json).result
        Check ($null -ne $response.content) 'Missing MCP response'
        $text = $response.content[0].text
        Check ([bool]$response.isError -eq $ExpectError.IsPresent) "Unexpected result for $tool"
        Check (!$text.Contains($active.vin)) 'Unexpected VIN disclosure'
        return $text
    } finally { if ($pipe) { $pipe.Dispose() } }
}

New-Item -ItemType Directory -Path $temp | Out-Null
$client = $null
try {
    # Give this copy a private pipe, even when the real launcher is running.
    $code = [IO.File]::ReadAllText("$bridge\VidaMcp.cs")
    Check ($code.Contains('private const string PipeName = "openvida_rpc";')) 'Cannot isolate test pipe'
    [IO.File]::WriteAllText($source, $code.Replace('"openvida_rpc"', '"' + $name + '"'))
    & "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:exe /platform:x86 "/out:$exe" `
        /r:System.Web.Extensions.dll /r:System.Data.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.dll `
        $source "$bridge\VinDecoder.cs" "$bridge\ManualTools.cs" "$repo\src\Core\VehicleIdentity.cs" `
        "$repo\src\Tabs\ManualIndex.cs" "$repo\src\Core\VersionInfo.cs"
    Check ($LASTEXITCODE -eq 0) 'MCP compilation failed'
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $start.RedirectStandardOutput = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $client = [Diagnostics.Process]::Start($start)
    $client.StandardInput.AutoFlush = $true
    $client.StandardInput.WriteLine('{"jsonrpc":"2.0","id":0,"method":"tools/list"}')
    $tools = ($client.StandardOutput.ReadLine() | ConvertFrom-Json).result.tools
    foreach ($tool in $search,$get) {
        $fields = ($tools | Where-Object name -eq $tool).inputSchema.properties
        foreach ($field in 'scope','vin','market','profile_id') { Check ($null -ne $fields.$field) "Missing $field" }
    }
    # Synthetic chassis and a pair of different revisions of Contact reel.
    $active = @{status='ok'; is_generic=$false; profile_id='0b00c8af84eb8470'; vin='YV1MS0000C2600000'; partner_group=1002}
    $library = @{query='Contact reel'; limit=1}
    Check ((Invoke-ManualTool $search $library) -match 'unrestricted library.*launcher unavailable') 'Offline fallback'
    Check ((Invoke-ManualTool $search $library @{status='ok';is_generic=$true}) -match 'generic browsing') 'Generic fallback'
    Check ((Invoke-ManualTool $search $library @{status='ok'}) -match 'lacks vehicle scope') 'Old launcher fallback'
    Check ((Invoke-ManualTool $search @{scope='vehicle';query='test'} -ExpectError) -match 'Vehicle required') 'Missing vehicle'
    Check ((Invoke-ManualTool $search @{vin=$active.vin;query='test'} -ExpectError) -match 'market') 'Partial inputs'
    Check ((Invoke-ManualTool $search @{query='test';scope='library';market=1002} -ExpectError) -match 'Remove vehicle') 'Conflicting scope'
    Check ((Invoke-ManualTool $search @{query='test'} @{status='ok';is_generic=$false} -ExpectError) -match 'Incomplete') 'Malformed IPC'
    Check ((Invoke-ManualTool $search @{query='contact reel';profile_id='0b00c8af84add183'} $active -ExpectError) -match 'does not match') 'Changed profile'
    Check ((Invoke-ManualTool $search $library 'stalled' -ExpectError) -match 'Could not read') 'Stalled launcher'
    Check ((Invoke-ManualTool $search @{query='test';scope='unknown'} -ExpectError) -match 'scope') 'Invalid scope'
    Check ((Invoke-ManualTool $search @{query='test';vin='bad';market=1002} -ExpectError) -match '17-character') 'Invalid VIN'
    Check ((Invoke-ManualTool $get @{document_id=-2065924537;scope='vehicle'} @{status='ok';is_generic=$true} -ExpectError) -match 'Vehicle required') 'Lost selection'
    $found = Invoke-ManualTool $search @{query='contact reel VCC-401146-3';limit=1} $active
    Check ($found -match 'Doc ID: -2065924537' -and $found -match 'Showing 1 of 1') 'Scoped search'
    $doc = Invoke-ManualTool $get @{document_id=-2065924537;scope='vehicle';profile_id=$active.profile_id} $active
    Check ($doc -match 'Workshop Procedure.*Contact reel') 'Exact row retrieval'
    Check ((Invoke-ManualTool $get @{document_id=-2065925242} $active -ExpectError) -match 'not applicable') 'Unrelated revision'
    Check ((Invoke-ManualTool $get @{document_id=-2065925242;scope='library'}) -match 'Workshop Procedure') 'Library opt-out'
    $offline = @{vin=$active.vin;market=1002;query='contact reel';limit=1}
    Check ((Invoke-ManualTool $search $offline) -match 'Showing 1 of 2') 'Explicit VIN and market'
    Check ((Invoke-ManualTool $get @{vin=$active.vin;market=1002;document_id=-2065924537}) -match 'Workshop Procedure') 'Offline document'
    Write-Host 'PASS: schemas, private status IPC, library fallback, VIN resolution, applicability and exact revisions.'
} finally {
    if ($client) {
        $client.StandardInput.Close()
        if (!$client.WaitForExit(5000)) { $client.Kill(); $client.WaitForExit() }
        $client.Dispose()
    }
    foreach ($path in $exe,$source) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path } }
    [IO.Directory]::Delete($temp)
}
