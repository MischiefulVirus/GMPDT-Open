# SPDX-License-Identifier: GPL-3.0-or-later
<#
Captures the main window of both GMPDT editors built on Windows as visual-parity evidence.

This script only launches the two executables it is given, waits a bounded time for a visible
main window, requests a common outer size, and records DPI, actual window dimensions and the
capture method. Runtime launch status is kept separate from screenshot status: a launch is
reported as "launched" even when its capture fails, and a nonblank PrintWindow bitmap is labeled
"candidate" (never "verified"). Only each editor's own HWND is captured via PrintWindow; no
desktop or screen capture is performed, so no desktop contents can reach the artifacts. A blank or
failed capture writes no PNG. No pixel comparison or pass/fail baseline is applied.

It uses only Windows and PowerShell built-in facilities (System.Drawing plus user32 P/Invoke).
#>
param(
    [string] $ArtifactsDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/windows-parity'),
    [int] $WindowTimeoutSeconds = 30,
    [int] $TargetOuterWidth = 1390,
    [int] $TargetOuterHeight = 880
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$ArtifactsDir = [System.IO.Path]::GetFullPath($ArtifactsDir)
New-Item -ItemType Directory -Path $ArtifactsDir -Force | Out-Null

$script:log = [System.Collections.Generic.List[string]]::new()
function Log([string] $message) {
    $line = '{0:HH:mm:ss} {1}' -f (Get-Date), $message
    Write-Host $line
    $script:log.Add($line)
}

try { Add-Type -AssemblyName System.Drawing.Common -ErrorAction Stop }
catch { Add-Type -AssemblyName System.Drawing }

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class ParityWin32 {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint ownerPid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
}
"@

# Report physical pixels so GetWindowRect describes the same coordinates as the render target.
[void][ParityWin32]::SetProcessDPIAware()

$script:enumPid = [uint32] 0
$script:enumFound = $null
function Find-MainWindow([int] $TargetProcessId) {
    $script:enumPid = [uint32] $TargetProcessId
    $script:enumFound = [System.Collections.Generic.List[object]]::new()
    $callback = [ParityWin32+EnumWindowsProc] {
        param([IntPtr] $hWnd, [IntPtr] $lParam)
        if (-not [ParityWin32]::IsWindowVisible($hWnd)) { return $true }
        [uint32] $owner = 0
        [void][ParityWin32]::GetWindowThreadProcessId($hWnd, [ref] $owner)
        if ($owner -ne $script:enumPid) { return $true }
        $length = [ParityWin32]::GetWindowTextLength($hWnd)
        if ($length -le 0) { return $true }
        $rect = [ParityWin32+RECT]::new()
        if (-not [ParityWin32]::GetWindowRect($hWnd, [ref] $rect)) { return $true }
        $width = $rect.Right - $rect.Left
        $height = $rect.Bottom - $rect.Top
        if ($width -le 0 -or $height -le 0) { return $true }
        $builder = [System.Text.StringBuilder]::new($length + 1)
        [void][ParityWin32]::GetWindowText($hWnd, $builder, $builder.Capacity)
        $script:enumFound.Add([pscustomobject]@{
            Handle = $hWnd; Title = $builder.ToString(); Rect = $rect
            Width = $width; Height = $height
        })
        return $true
    }
    [void][ParityWin32]::EnumWindows($callback, [IntPtr]::Zero)
    if ($script:enumFound.Count -eq 0) { return $null }
    $titled = $script:enumFound | Where-Object { $_.Title -like '*GMPDT*' } | Select-Object -First 1
    if ($titled) { return $titled }
    return ($script:enumFound | Sort-Object Width -Descending | Select-Object -First 1)
}

function Test-BlankBitmap([System.Drawing.Bitmap] $Bitmap) {
    $stepX = [Math]::Max(1, [int] ($Bitmap.Width / 16))
    $stepY = [Math]::Max(1, [int] ($Bitmap.Height / 16))
    $colors = [System.Collections.Generic.HashSet[int]]::new()
    for ($y = 0; $y -lt $Bitmap.Height; $y += $stepY) {
        for ($x = 0; $x -lt $Bitmap.Width; $x += $stepX) {
            [void] $colors.Add($Bitmap.GetPixel($x, $y).ToArgb())
            if ($colors.Count -gt 1) { return $false }
        }
    }
    return $true
}

function Capture-Window($Window, [string] $PngPath) {
    $capture = [ordered]@{
        method = 'none'; status = 'failed'; note = ''; blank = $true
        imageWidth = 0; imageHeight = 0; png = ''
    }
    $width = $Window.Width
    $height = $Window.Height

    $bitmap = $null
    $graphics = $null
    $hdc = [IntPtr]::Zero
    $printed = $false
    try {
        # PrintWindow captures only this HWND; it does not depend on stacking order and covers
        # off-screen windows, so no desktop pixels can leak into the artifact.
        try {
            $bitmap = [System.Drawing.Bitmap]::new($width, $height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            $hdc = $graphics.GetHdc()
            $printed = [ParityWin32]::PrintWindow($Window.Handle, $hdc, 2)  # PW_RENDERFULLCONTENT
        }
        finally {
            if ($graphics -ne $null -and $hdc -ne [IntPtr]::Zero) {
                try { $graphics.ReleaseHdc($hdc) } catch { }
            }
            if ($graphics -ne $null) {
                try { $graphics.Dispose() } catch { }
            }
        }

        $capture.method = 'PrintWindow'
        if (-not $printed) {
            $capture.status = 'failed'
            $capture.note = 'PrintWindow returned false'
            return $capture
        }
        if (Test-BlankBitmap $bitmap) {
            $capture.status = 'blank'
            $capture.note = 'PrintWindow produced a blank bitmap; no PNG written'
            return $capture
        }
        $capture.imageWidth = $bitmap.Width
        $capture.imageHeight = $bitmap.Height
        $bitmap.Save($PngPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $capture.png = $PngPath
        $capture.blank = $false
        $capture.status = 'candidate'
        $capture.note = 'nonblank PrintWindow bitmap; candidate evidence, not pixel-verified'
        return $capture
    }
    finally {
        if ($bitmap -ne $null) {
            try { $bitmap.Dispose() } catch { }
        }
    }
}

$script:runtimeFailed = $false
$results = [System.Collections.Generic.List[object]]::new()

function Close-Process($Process, [string] $Name) {
    if ($null -eq $Process) { return }
    try {
        if (-not $Process.HasExited) {
            [void] $Process.CloseMainWindow()
            if (-not $Process.WaitForExit(5000)) {
                $Process.Kill()
                [void] $Process.WaitForExit(5000)
            }
        }
    }
    catch {
        Log "WARNING [$Name]: could not close process $($Process.Id): $($_.Exception.Message)"
    }
    finally {
        $Process.Dispose()
    }
}

function Invoke-EditorCapture($Engine) {
    $result = [ordered]@{
        name = $Engine.name; executable = $Engine.exe
        runtimeLaunch = 'failed'; screenshot = 'failed'
        processId = 0; windowTitle = ''; dpi = 0
        requestedOuterWidth = $TargetOuterWidth; requestedOuterHeight = $TargetOuterHeight
        sizeApplied = $false
        outerWidth = 0; outerHeight = 0; clientWidth = 0; clientHeight = 0
        imageWidth = 0; imageHeight = 0; sizeMatchesOuter = $false
        captureMethod = 'none'; png = ''; note = ''
    }

    if (-not (Test-Path -LiteralPath $Engine.exe -PathType Leaf)) {
        $result.note = "executable not found: $($Engine.exe)"
        Log "[$($Engine.name)] RUNTIME FAILED: $($result.note)"
        $script:runtimeFailed = $true
        return $result
    }

    $process = $null
    try {
        Log "[$($Engine.name)] launching $($Engine.exe)"
        $startInfo = [System.Diagnostics.ProcessStartInfo]::new($Engine.exe)
        $startInfo.WorkingDirectory = (Split-Path -Parent $Engine.exe)
        $startInfo.UseShellExecute = $true
        $process = [System.Diagnostics.Process]::Start($startInfo)
        $result.processId = $process.Id

        $deadline = (Get-Date).AddSeconds($WindowTimeoutSeconds)
        $window = $null
        while ((Get-Date) -lt $deadline) {
            if ($process.HasExited) { break }
            $window = Find-MainWindow $process.Id
            if ($window) { break }
            Start-Sleep -Milliseconds 250
        }

        if (-not $window) {
            $reason = if ($process.HasExited) {
                "process exited with code $($process.ExitCode)"
            } else {
                "no visible main window within $WindowTimeoutSeconds s"
            }
            $result.note = $reason
            Log "[$($Engine.name)] RUNTIME FAILED: $reason"
            $script:runtimeFailed = $true
            return $result
        }

        Start-Sleep -Milliseconds 1200  # let the first frame paint
        $result.runtimeLaunch = 'launched'
        $result.windowTitle = $window.Title

        # Request the same outer size for both editors, without changing z-order or activating.
        $swpFlags = 0x0002 -bor 0x0004 -bor 0x0010  # SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE
        $sizeSet = [ParityWin32]::SetWindowPos($window.Handle, [IntPtr]::Zero,
            0, 0, $TargetOuterWidth, $TargetOuterHeight, [uint32] $swpFlags)
        $result.sizeApplied = [bool] $sizeSet
        if (-not $sizeSet) {
            Log "[$($Engine.name)] WARNING: SetWindowPos to ${TargetOuterWidth}x${TargetOuterHeight} returned false"
        }
        Start-Sleep -Milliseconds 400

        # Re-query the actual outer size; never assume the resize request took effect.
        $actual = [ParityWin32+RECT]::new()
        if ([ParityWin32]::GetWindowRect($window.Handle, [ref] $actual)) {
            $window.Rect = $actual
            $window.Width = $actual.Right - $actual.Left
            $window.Height = $actual.Bottom - $actual.Top
        }
        else {
            Log "[$($Engine.name)] WARNING: GetWindowRect failed after resize; window size unknown"
        }
        $result.outerWidth = $window.Width
        $result.outerHeight = $window.Height

        $clientRect = [ParityWin32+RECT]::new()
        if ([ParityWin32]::GetClientRect($window.Handle, [ref] $clientRect)) {
            $result.clientWidth = $clientRect.Right - $clientRect.Left
            $result.clientHeight = $clientRect.Bottom - $clientRect.Top
        }
        # Record the DPI the API actually reports; leave 0 when unknown rather than assuming 96.
        try { $result.dpi = [ParityWin32]::GetDpiForWindow($window.Handle) } catch { $result.dpi = 0 }

        $pngPath = Join-Path $ArtifactsDir $Engine.png
        try {
            $capture = Capture-Window $window $pngPath
            $result.screenshot = $capture.status
            $result.captureMethod = $capture.method
            $result.imageWidth = $capture.imageWidth
            $result.imageHeight = $capture.imageHeight
            $result.png = $capture.png
            $result.sizeMatchesOuter = ($capture.imageWidth -eq $window.Width -and $capture.imageHeight -eq $window.Height)
            $result.note = $capture.note
        }
        catch {
            # A capture problem is recorded as a failed capture; the launch still counts as launched.
            $result.screenshot = 'failed'
            $result.captureMethod = 'none'
            $result.png = ''
            $result.note = "capture error: $($_.Exception.Message)"
        }

        Log ("[$($Engine.name)] launched (pid {0}), window '{1}' {2}x{3} (requested {4}x{5}, applied={6}), client {7}x{8}, dpi {9}, capture={10} via {11}" -f `
            $process.Id, $window.Title, $window.Width, $window.Height, $TargetOuterWidth, $TargetOuterHeight,
            $result.sizeApplied, $result.clientWidth, $result.clientHeight,
            $result.dpi, $result.screenshot, $result.captureMethod)
        if ($result.screenshot -ne 'candidate') {
            Log "[$($Engine.name)] NOTE: screenshot $($result.screenshot.ToUpper()): $($result.note)"
        }
        return $result
    }
    finally {
        # Shut down this editor before the next one launches, so runners never pile up processes.
        Close-Process $process $Engine.name
    }
}

$engines = @(
    [pscustomobject]@{
        name = 'WinForms'
        exe = Join-Path $repoRoot 'bin/Release/net10.0-windows/GMPDT.exe'
        png = 'winforms-gmpdt.png'
    },
    [pscustomobject]@{
        name = 'Avalonia'
        exe = Join-Path $repoRoot 'src/Gmpdt.Desktop/bin/Release/net10.0/GMPDT.Linux.exe'
        png = 'avalonia-gmpdt-linux.png'
    }
)
foreach ($engine in $engines) {
    try {
        $results.Add((Invoke-EditorCapture $engine))
    }
    catch {
        $script:runtimeFailed = $true
        $message = "unexpected error: $($_.Exception.Message)"
        Log "[$($engine.name)] RUNTIME FAILED: $message"
        $results.Add([ordered]@{
            name = $engine.name; executable = $engine.exe
            runtimeLaunch = 'failed'; screenshot = 'failed'; note = $message
        })
    }
}

$launchedCount = @($results | Where-Object { $_.runtimeLaunch -eq 'launched' }).Count
$candidateCount = @($results | Where-Object { $_.screenshot -eq 'candidate' }).Count

$runtimeStatus = if ($script:runtimeFailed) { 'failed' } else { 'ok' }
$summary = [ordered]@{
    commit = $env:GITHUB_SHA
    generatedAt = (Get-Date).ToString('o')
    windowTimeoutSeconds = $WindowTimeoutSeconds
    requestedOuterWidth = $TargetOuterWidth
    requestedOuterHeight = $TargetOuterHeight
    runtimeLaunch = $runtimeStatus
    note = 'Screenshots are candidate evidence only (own HWND via PrintWindow). No pixel comparison or pass/fail baseline is applied.'
    launchedEditors = $launchedCount
    candidateScreenshots = $candidateCount
    editors = $results.ToArray()
}
$summaryPath = Join-Path $ArtifactsDir 'summary.json'
$summary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $summaryPath -Encoding utf8

Log "Runtime launch: $launchedCount/$($results.Count) editors. Candidate screenshots: $candidateCount/$($results.Count)."
Log "Wrote $summaryPath"

$logPath = Join-Path $ArtifactsDir 'capture.log'
$script:log | Set-Content -LiteralPath $logPath -Encoding utf8

if ($script:runtimeFailed) {
    Log 'RESULT: runtime launch failed; see summary.json. Screenshot status is reported separately.'
    exit 1
}
Log 'RESULT: both editors launched; candidate screenshot evidence recorded. No parity claim is made.'
exit 0
