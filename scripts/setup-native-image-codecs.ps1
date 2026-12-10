# SPDX-License-Identifier: GPL-3.0-or-later
param(
    [Parameter(Mandatory)][ValidateSet('linux-x64', 'win-x64')][string] $Rid,
    [Parameter(Mandatory)][string] $WorkDir,
    [Parameter(Mandatory)][string] $Output
)
$ErrorActionPreference = 'Stop'
$null = New-Item -Force -ItemType Directory $WorkDir
$name = if ($Rid -eq 'win-x64') { 'zig-x86_64-windows-0.15.2.zip' } else { 'zig-x86_64-linux-0.15.2.tar.xz' }
$sha = if ($Rid -eq 'win-x64') {
    '3a0ed1e8799a2f8ce2a6e6290a9ff22e6906f8227865911fb7ddedc3cc14cb0c'
} else {
    '02aa270f183da276e5b5920b1dac44a63f1a49e55050ebde3aecc9eb82f93239'
}
$archive = Join-Path $WorkDir $name
Invoke-WebRequest "https://ziglang.org/download/0.15.2/$name" -OutFile $archive
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $archive).Hash -ne $sha) { throw 'Unexpected Zig archive hash.' }
if ($Rid -eq 'win-x64') {
    Expand-Archive -LiteralPath $archive -DestinationPath $WorkDir
    $zig = Join-Path $WorkDir 'zig-x86_64-windows-0.15.2/zig.exe'
} else {
    tar -xJf $archive -C $WorkDir
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    $zig = Join-Path $WorkDir 'zig-x86_64-linux-0.15.2/zig'
}
python "$PSScriptRoot/build-native-image-codecs.py" --zig $zig --cache (Join-Path $WorkDir 'sources') --output $Output --rid $Rid
exit $LASTEXITCODE
