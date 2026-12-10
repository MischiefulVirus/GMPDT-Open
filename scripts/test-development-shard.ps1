# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding(DefaultParameterSetName = 'Run')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Run')] [string] $Project,
    [Parameter(Mandatory, ParameterSetName = 'Inspect')] [string] $InspectAssembly,
    [Parameter(Mandatory)] [ValidateRange(1, 4)] [int] $Shard,
    [Parameter(Mandatory, ParameterSetName = 'Run')] [string] $ResultsDirectory
)

$ErrorActionPreference = 'Stop'
$shardCount = 4
$config = 'Release'

if ($PSCmdlet.ParameterSetName -eq 'Run') {
    $Project = (Resolve-Path -LiteralPath $Project).Path
    & dotnet build $Project -c $config -p:NuGetLockFilePath=packages.candidate.lock.json
    if ($LASTEXITCODE -ne 0) { throw "Development test build failed ($LASTEXITCODE)." }
    $target = & dotnet msbuild $Project -nologo -p:Configuration=$config -getProperty:TargetPath
    if ($LASTEXITCODE -ne 0 -or @($target).Count -ne 1) { throw 'Could not determine the test assembly path.' }
    $assembly = (Resolve-Path -LiteralPath $target.Trim()).Path
} else {
    $assembly = (Resolve-Path -LiteralPath $InspectAssembly).Path
}

# Compare the exact discovered methods, not just process exit or a count. xUnit's
# method inventory is unexpanded; TRX reports all theory rows, which we collapse
# to methods only for this check. The test filter selects every row in each class.
function Read-XunitInventory {
    # Capture the entire stdout as a string, rather than depending on how the
    # Actions PowerShell host breaks native output into pipeline records. Keep
    # runner diagnostics on stderr and disable environment-selected reporters.
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($arg in @($assembly, '-list', 'methods/json', '-noAutoReporters', '-noColor')) {
        $start.ArgumentList.Add($arg)
    }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $raw = $stdout.GetAwaiter().GetResult().Trim()
        if ($process.ExitCode -eq 0 -and $raw.StartsWith('[') -and $raw.EndsWith(']')) {
            try { return (ConvertFrom-Json -InputObject $raw -NoEnumerate) }
            catch { Write-Host "Invalid discovery JSON: $($_.Exception.GetType().Name)." }
        }
        $details = $stderr.GetAwaiter().GetResult().Trim()
        if (!$details -and !$raw.StartsWith('[')) { $details = $raw }
        # Keep Actions diagnostics bounded and quote each line as ordinary text.
        $sample = $details.Substring(0, [Math]::Min(400, $details.Length))
        Write-Host "xUnit discovery returned exit $($process.ExitCode), $($raw.Length) stdout characters."
        if ($sample) { $sample -split '\r?\n' | ForEach-Object { Write-Host "  xUnit: $_" } }
        return $null
    } finally { $process.Dispose() }
}

$methods = Read-XunitInventory
if ($null -eq $methods) {
    Write-Host 'Retrying discovery once without running any tests.'
    $methods = Read-XunitInventory
}
if ($null -eq $methods) { throw 'xUnit did not return a JSON method inventory.' }
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$byClass = [Collections.Generic.Dictionary[string, Collections.Generic.List[string]]]::new([StringComparer]::Ordinal)
foreach ($method in $methods) {
    if ($method -isnot [string] -or $method -cnotmatch '^[A-Za-z_]\w*(?:[.+][A-Za-z_]\w*)+\.[A-Za-z_]\w*$' -or !$seen.Add($method)) {
        throw "Unexpected or duplicate test method in discovery: $method"
    }
    $class = $method.Substring(0, $method.LastIndexOf('.'))
    if (!$byClass.ContainsKey($class)) { $byClass.Add($class, [Collections.Generic.List[string]]::new()) }
    $byClass[$class].Add($method)
}
if ($byClass.Count -lt $shardCount) { throw 'Too few discovered classes to create all development shards.' }

# A few slow classes take substantially longer than their method count suggests.
# Seconds from the 7b8232a Windows development baseline; new classes use the
# suite-wide estimate and are always assigned, independent of these hints.
$observed = [Collections.Generic.Dictionary[string, double]]::new([StringComparer]::Ordinal)
$observed.Add('Gmpdt.UiTests.UiTests', 15.7)
$observed.Add('Gmpdt.UiTests.McpBridgeParityTests', 9.5)
$observed.Add('Gmpdt.UiTests.LayerPropertiesTests', 4.0)
$observed.Add('Gmpdt.UiTests.PrecisionFileIntakeTests', 3.8)
$observed.Add('Gmpdt.UiTests.WorkspaceCommandParityTests', 3.5)
$observed.Add('Gmpdt.UiTests.UpdateUiTests', 3.5)
$observed.Add('Gmpdt.UiTests.UpdateDeferredNoticeTests', 2.0)
$weighted = foreach ($class in $byClass.Keys) {
    $estimate = [Math]::Max(0.1, $byClass[$class].Count * 0.18)
    if ($observed.ContainsKey($class)) { $estimate = [Math]::Max($estimate, $observed[$class]) }
    [pscustomobject]@{ Class = $class; Weight = $estimate }
}
$bins = @(1..$shardCount | ForEach-Object {
    [pscustomobject]@{ Id = $_; Weight = 0.0; Classes = [Collections.Generic.List[string]]::new() }
})
foreach ($entry in ($weighted | Sort-Object -Culture en-US -CaseSensitive -Property @{ Expression = 'Weight'; Descending = $true }, Class)) {
    $bin = $bins | Sort-Object Weight, Id | Select-Object -First 1
    $bin.Classes.Add($entry.Class)
    $bin.Weight += $entry.Weight
}
$assigned = @($bins | ForEach-Object { $_.Classes })
if ($assigned.Count -ne $byClass.Count -or @($assigned | Sort-Object -CaseSensitive -Unique).Count -ne $byClass.Count) {
    throw 'Development shard plan is not an exact partition of the discovered classes.'
}

$selected = $bins[$Shard - 1]
$expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($class in $selected.Classes) { $expected.UnionWith($byClass[$class]) }
if (!$expected.Count) { throw "Development shard $Shard has no tests." }
if ($PSCmdlet.ParameterSetName -eq 'Inspect') {
    [pscustomobject]@{
        Shard = $Shard; Classes = @($selected.Classes.ToArray()); Methods = @($expected)
        DiscoveredMethods = $seen.Count; EstimatedSeconds = [Math]::Round($selected.Weight, 2)
    } | ConvertTo-Json -Depth 3 -Compress
    return
}

Write-Host "Development shard $Shard/${shardCount}: $($selected.Classes.Count) classes, $($expected.Count)/$($seen.Count) methods."
# Record a cross-runner inventory fingerprint without exposing private data; a
# release verifier can compare all shard hashes per OS alongside the TRX counts.
$inventoryText = (@($seen) | Sort-Object -Culture en-US -CaseSensitive) -join "`n"
$inventoryHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($inventoryText)))
Write-Host "Development inventory SHA-256: $inventoryHash"
# A trailing dot gives a class boundary so e.g. FooTests never selects FooTestsExtra.
$filter = ($selected.Classes | ForEach-Object { "FullyQualifiedName~$_." }) -join '|'
$null = New-Item -ItemType Directory -Path $ResultsDirectory -Force
$fileName = "development-shard-$Shard.trx"
$file = Join-Path $ResultsDirectory $fileName
if (Test-Path -LiteralPath $file) { throw 'Refusing to reuse a stale development result file.' }
$testArgs = @($Project, '-c', $config, '--no-build', '--no-restore', '-p:NuGetLockFilePath=packages.candidate.lock.json',
    '--filter', $filter, '--logger', "trx;LogFileName=$fileName", '--results-directory', $ResultsDirectory)
& (Join-Path $PSScriptRoot 'test-release-candidate.ps1') -TestArguments $testArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$xmlSettings = [Xml.XmlReaderSettings]::new()
$xmlSettings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
$reader = [Xml.XmlReader]::Create((Resolve-Path -LiteralPath $file).Path, $xmlSettings)
try {
    $report = [Xml.XmlDocument]::new()
    $report.XmlResolver = $null
    $report.Load($reader)
} finally { $reader.Dispose() }
$definitionMethods = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
foreach ($definition in $report.SelectNodes("//*[local-name()='UnitTest']")) {
    $testMethod = $definition.SelectSingleNode("*[local-name()='TestMethod']")
    if ($null -eq $testMethod) { throw 'TRX test definition is missing its method.' }
    $definitionMethods.Add($definition.GetAttribute('id'),
        $testMethod.GetAttribute('className') + '.' + $testMethod.GetAttribute('name'))
}
$actual = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$results = $report.SelectNodes("//*[local-name()='UnitTestResult']")
foreach ($result in $results) {
    $testId = $result.GetAttribute('testId')
    if (!$definitionMethods.ContainsKey($testId)) { throw 'TRX result lacks a matching test definition.' }
    if ($result.GetAttribute('outcome') -cnotin @('Passed', 'NotExecuted')) {
        throw "Development shard reported a non-passing test: $($result.GetAttribute('testName'))"
    }
    $null = $actual.Add($definitionMethods[$testId])
}
if (!$actual.Count -or !$actual.SetEquals($expected)) {
    $missing = @($expected | Where-Object { !$actual.Contains($_) } | Sort-Object) -join ', '
    $unexpected = @($actual | Where-Object { !$expected.Contains($_) } | Sort-Object) -join ', '
    throw "Development shard $Shard coverage mismatch. Missing: [$missing]. Unexpected: [$unexpected]."
}
Write-Host "Verified development shard ${Shard}: $($actual.Count) expected methods across $($results.Count) reported cases."
