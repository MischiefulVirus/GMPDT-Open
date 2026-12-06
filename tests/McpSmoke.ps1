# SPDX-License-Identifier: GPL-3.0-or-later
param(
    [string] $EditorPath = (Join-Path $PSScriptRoot '../bin/Release/net10.0-windows/GMPDT.exe'),
    [string] $BridgePath = (Join-Path $PSScriptRoot '../Mcp/bin/Release/net10.0/GMPDT.Mcp.exe'),
    [switch] $ExpectBasicCodecs
)
$ErrorActionPreference = 'Stop'
$editor = $null
$bridge = $null
$temp = Join-Path ([IO.Path]::GetTempPath()) ('GMPDT-smoke-' + [guid]::NewGuid() + '.png')
$editorExe = (Resolve-Path -LiteralPath $EditorPath).Path
$bridgeExe = (Resolve-Path -LiteralPath $BridgePath).Path

function Receive {
    $line = $bridge.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(20)).GetAwaiter().GetResult()
    if ($null -eq $line) { throw 'MCP bridge closed stdout.' }
    return ConvertFrom-Json -AsHashtable -InputObject $line
}
function Rpc([string] $method, [hashtable] $params = @{}) {
    $script:sequence++
    $bridge.StandardInput.WriteLine((ConvertTo-Json -Compress -Depth 20 @{
        jsonrpc='2.0'; id=$script:sequence; method=$method; params=$params
    }))
    $response = Receive
    if ($response.jsonrpc -ne '2.0' -or $response.id -ne $script:sequence) { throw "Invalid reply to $method." }
    return $response
}
function Tool([string] $name, [hashtable] $arguments = @{}) {
    $response = Rpc 'tools/call' @{name=$name; arguments=$arguments}
    if (!$response.result -or $response.result.isError) { throw "Tool $name failed: $($response | ConvertTo-Json -Depth 8 -Compress)" }
    return $response.result.content[0]
}

try {
    $editor = Start-Process -FilePath $editorExe -ArgumentList '--enable-mcp' -WindowStyle Hidden -PassThru
    if (!$editor.WaitForInputIdle(15000)) { throw 'Editor startup timed out.' }
    $info = [Diagnostics.ProcessStartInfo]::new($bridgeExe)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.ArgumentList.Add('--pid')
    $info.ArgumentList.Add([string]$editor.Id)
    $bridge = [Diagnostics.Process]::Start($info)
    $bridge.StandardInput.AutoFlush = $true
    $script:sequence = 0

    $bridge.StandardInput.WriteLine('{')
    if ((Receive).error.code -ne -32700) { throw 'Expected JSON parse error.' }
    $init = Rpc 'initialize' @{protocolVersion='2025-03-26'; capabilities=@{}; clientInfo=@{name='gmpdt-smoke'; version='1'}}
    if ($init.result.protocolVersion -ne '2025-03-26') { throw 'Expected negotiated version.' }
    $bridge.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
    $null = Rpc 'ping'
    if ((Rpc 'unsupported/method').error.code -ne -32601) { throw 'Expected method error.' }
    $tools = (Rpc 'tools/list').result.tools
    if ($tools.Count -ne 53 -or ($tools.name | Sort-Object -Unique).Count -ne 53) { throw 'Expected 53 unique tools.' }
    if ((Rpc 'tools/call' @{name='new_image';arguments=@{width=0;height=32}}).error.code -ne -32602) {
        throw 'Invalid dimensions passed schema validation.'
    }
    if ((Rpc 'tools/call' @{name='paint_stroke';arguments=@{points=@(@{x='bad';y=8})}}).error.code -ne -32602) {
        throw 'Invalid nested arguments passed schema validation.'
    }
    $state = $null
    for ($attempt = 0; $attempt -lt 8; $attempt++) {
        if ($editor.HasExited) { throw "Editor exited with code $($editor.ExitCode) before opening its MCP pipe." }
        $state = Rpc 'tools/call' @{name='get_state'; arguments=@{}}
        if ($state.result -and !$state.result.isError) { break }
        Start-Sleep -Milliseconds 250
    }
    if (!$state.result -or $state.result.isError) { throw "Editor MCP startup failed: $($state | ConvertTo-Json -Depth 8 -Compress)" }
    $null = Tool 'new_image' @{width=64;height=48;transparent=$true;name='MCP smoke'}
    $null = Tool 'paint_stroke' @{size=10;hardness=100;points=@(@{x=10;y=12},@{x=20;y=12})}
    $pixel = (Tool 'sample_pixel' @{x=15;y=12}).text
    if ($pixel -notmatch 'FF000000') { throw "Paint did not produce the expected black pixel: $pixel" }
    $preview = Tool 'get_preview' @{maxSize=64}
    if ($preview.type -ne 'image' -or $preview.mimeType -ne 'image/png') { throw 'Expected an MCP PNG image.' }
    $png = [Convert]::FromBase64String($preview.data)
    if ([Convert]::ToHexString($png,0,8) -ne '89504E470D0A1A0A') { throw 'Invalid PNG response.' }
    $null = Tool 'save_as' @{path=$temp}
    if (!(Test-Path -LiteralPath $temp -PathType Leaf)) { throw 'Editor did not export the scratch image.' }
    if ($ExpectBasicCodecs) {
        $unsupported = Rpc 'tools/call' @{name='save_as';arguments=@{path=[IO.Path]::ChangeExtension($temp,'.webp')}}
        if (!$unsupported.result.isError) { throw 'Publication profile unexpectedly supports WebP export.' }
    }
    $palettes = (Tool 'list_palettes').text
    if ($palettes -notmatch 'builtin:iron-oxide' -or $palettes -match 'builtin:gamblin-classic') {
        throw 'The editor did not expose the audited built-in palette library.'
    }
    $null = Tool 'history' @{action='undo'}
    if ((Tool 'sample_pixel' @{x=15;y=12}).text -notmatch '#00000000') { throw 'Undo did not restore transparency.' }
    'Verified 53 advertised schemas, stdio and pipe round trips, errors, painting, PNG preview and export, and undo.'
}
finally {
    foreach ($process in @($bridge, $editor)) {
        if ($process) {
            if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
            $process.Dispose()
        }
    }
    if (Test-Path -LiteralPath $temp -PathType Leaf) { Remove-Item -LiteralPath $temp }
    $webp = [IO.Path]::ChangeExtension($temp,'.webp')
    if (Test-Path -LiteralPath $webp -PathType Leaf) { Remove-Item -LiteralPath $webp }
}
