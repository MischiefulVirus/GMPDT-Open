# SPDX-License-Identifier: GPL-3.0-or-later
# Retry the upstream xUnit discovery failure once, never a failed test.
# https://github.com/xunit/xunit/issues/3576
param([Parameter(Mandatory)] [string[]] $TestArguments)
$log = [IO.Path]::GetTempFileName()
try {
    & dotnet test @testArguments 2>&1 | Tee-Object -FilePath $log
    $code = $LASTEXITCODE
    if ($code -ne 0 -and $IsWindows) {
        $output = Get-Content -LiteralPath $log -Raw
        if ($output.Contains('Test process did not return valid JSON (non-object)') -and
            $output.Contains('Waiting 10 seconds for foreground threads to exit') -and
            $output.Contains('No test is available') -and
            $output -notmatch 'Failed:\s*[1-9]' -and $output -notmatch '\[FAIL\]') {
            Write-Host 'Retrying once: xUnit wrote a process-exit message during test discovery.'
            & dotnet test @testArguments
            $code = $LASTEXITCODE
        }
    }
    exit $code
}
finally {
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
}
