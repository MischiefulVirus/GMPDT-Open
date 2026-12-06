$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (git status --porcelain) { throw 'Build releases from a clean Git commit.' }
    if ($LASTEXITCODE -ne 0) { throw 'Git is required to match source with this release.' }
    $work = Join-Path ([IO.Path]::GetTempPath()) ('GMPDT-release-' + [guid]::NewGuid())
    $package = Join-Path $work 'package'
    $editor = Join-Path $work 'editor'
    $bridge = Join-Path $work 'bridge'
    $out = (New-Item -ItemType Directory -Force 'dist').FullName
    $options = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=None', '-p:DebugSymbols=false',
        '-p:EnableMagickCodecs=false', '-p:RuntimeFrameworkVersion=10.0.15', '-p:NuGetLockFilePath=packages.publish.lock.json')

    function Assert-MatchingPackages($projectFolder, $lockFile) {
        $expected = (Get-Content (Join-Path $projectFolder $lockFile) -Raw | ConvertFrom-Json -AsHashtable).dependencies
        $actual = (Get-Content (Join-Path $projectFolder 'packages.publish.lock.json') -Raw | ConvertFrom-Json -AsHashtable).dependencies
        foreach ($framework in $expected.Keys) {
            foreach ($id in $expected[$framework].Keys) {
                $entry = $expected[$framework][$id]
                if ($entry.type -eq 'Project') { continue }
                $publishEntry = $actual[$framework][$id]
                if ($entry.resolved -ne $publishEntry.resolved -or $entry.contentHash -ne $publishEntry.contentHash) {
                    throw "Publish resolved a different $id dependency for $framework."
                }
            }
        }
    }

    foreach ($project in 'PaintClone.csproj','Mcp/PaintClone.Mcp.csproj') {
        dotnet restore $project -r win-x64 --use-lock-file --force-evaluate -p:SelfContained=false -p:RuntimeFrameworkVersion=10.0.15 -p:PublishSingleFile=true -p:EnableMagickCodecs=false -p:NuGetLockFilePath=packages.publish.lock.json
        if ($LASTEXITCODE -ne 0) { throw "Restore failed for $project." }
    }
    Assert-MatchingPackages '.' 'packages.lock.json'
    Assert-MatchingPackages 'Mcp' 'packages.lock.json'
    $assets = Get-Content obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable
    if ($assets.libraries.Keys -like 'Magick.*') { throw 'The publication profile must not resolve Magick.NET packages.' }

    dotnet publish PaintClone.csproj @options --no-restore -o $editor
    if ($LASTEXITCODE -ne 0) { throw 'PaintClone publish failed.' }
    dotnet publish Mcp/PaintClone.Mcp.csproj @options --no-restore -o $bridge
    if ($LASTEXITCODE -ne 0) { throw 'MCP bridge publish failed.' }
    foreach ($configPath in 'bin/Release/net10.0-windows/win-x64/GMPDT.runtimeconfig.json',
        'Mcp/bin/Release/net10.0/win-x64/GMPDT.Mcp.runtimeconfig.json') {
        $config = (Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json -AsHashtable).runtimeOptions
        if ($config.ContainsKey('includedFrameworks') -or (!$config.framework -and !$config.frameworks)) {
            throw "$configPath must declare the separately installed .NET runtime."
        }
    }
    ./tests/McpSmoke.ps1 -EditorPath (Join-Path $editor 'GMPDT.exe') -BridgePath (Join-Path $bridge 'GMPDT.Mcp.exe') -ExpectBasicCodecs

    $null = New-Item -ItemType Directory -Force $package
    Copy-Item -LiteralPath (Join-Path $editor 'GMPDT.exe'),(Join-Path $bridge 'GMPDT.Mcp.exe') -Destination $package
    Copy-Item -LiteralPath 'docs/PAINTCLONE-GUIDE.md','docs/PAINTCLONE-PLUGIN-SDK.md','docs/REFERENCE.md','docs/MCP.md','LICENSE' -Destination $package
    Copy-Item -LiteralPath 'Mcp/LICENSE' -Destination (Join-Path $package 'MCP-LICENSE.txt')
    Copy-Item -LiteralPath 'PluginSdk/LICENSE' -Destination (Join-Path $package 'PLUGIN-SDK-LICENSE.txt')
    $notices = (New-Item -ItemType Directory -Force (Join-Path $package 'third-party')).FullName
    Get-ChildItem -LiteralPath 'licenses/third-party' -File -Exclude 'Magick.NET.txt' | Copy-Item -Destination $notices
    $starter = Join-Path $work 'starter'
    $null = New-Item -ItemType Directory -Force $starter
    Get-ChildItem -LiteralPath 'PluginStarter' -File | Copy-Item -Destination $starter
    Copy-Item -LiteralPath 'PluginSdk/bin/Release/net8.0/PaintClone.PluginSdk.dll','docs/PAINTCLONE-PLUGIN-SDK.md' -Destination $starter
    Copy-Item -LiteralPath 'PluginSdk/LICENSE' -Destination (Join-Path $starter 'SDK-LICENSE.txt')
    Compress-Archive -Path (Join-Path $starter '*') -DestinationPath (Join-Path $package 'GMPDT.PluginStarter.zip')

    Copy-Item -LiteralPath (Join-Path $package 'GMPDT.exe') -Destination $out -Force
    Copy-Item -LiteralPath 'LICENSE' -Destination $out -Force
    $noticePaths = @('third-party','MCP-LICENSE.txt','PLUGIN-SDK-LICENSE.txt','LICENSE') |
        ForEach-Object { Join-Path $package $_ }
    Compress-Archive -LiteralPath $noticePaths -DestinationPath (Join-Path $out 'GMPDT-notices.zip') -Force
    Compress-Archive -Path (Join-Path $package '*') -DestinationPath (Join-Path $out 'GMPDT-win-x64.zip') -Force
    git archive --format=zip --prefix=GMPDT-source/ -o (Join-Path $out 'GMPDT-source.zip') HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Could not archive corresponding project source.' }
    @('GMPDT.exe', 'GMPDT-win-x64.zip', 'GMPDT-source.zip', 'GMPDT-notices.zip') | ForEach-Object {
        $hash = (Get-FileHash -LiteralPath (Join-Path $out $_) -Algorithm SHA256).Hash
        "$hash  $_"
    } | Set-Content -LiteralPath (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii
}
finally {
    Pop-Location
    if ($work -and (Test-Path -LiteralPath $work)) {
        $resolved = (Resolve-Path -LiteralPath $work).Path
        $parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([char[]]"\/")
        if ((Split-Path $resolved) -eq $parent -and (Split-Path $resolved -Leaf) -like 'GMPDT-release-*') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
