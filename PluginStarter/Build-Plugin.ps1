$ErrorActionPreference = 'Stop'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'plugin.json') -Raw | ConvertFrom-Json
if ($manifest.id -cnotmatch '^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$') {
    throw 'Set a lowercase package ID such as yourname.effect in plugin.json.'
}
$projects = @(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.csproj')
if ($projects.Count -ne 1) { throw 'Keep one plugin project file in the starter folder.' }
$root = Join-Path $PSScriptRoot '.plugins'
$package = Join-Path $root $manifest.id
dotnet publish $projects[0].FullName -c Release --self-contained false -o $package
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }
if (!(Test-Path -LiteralPath (Join-Path $package $manifest.assembly) -PathType Leaf)) {
    throw 'The manifest DLL filename does not match the assembled output.'
}
Write-Output "Plugin folder: $package"
Write-Output "Plugin root: $root"
Write-Output "Plugin ID: $($manifest.id)"
