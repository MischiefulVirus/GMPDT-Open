# SPDX-License-Identifier: GPL-3.0-or-later
[CmdletBinding()]
param(
    [string[]] $Area,
    [string[]] $Class,
    [switch] $List,
    [switch] $Plan,
    [switch] $NoBuild,
    [string] $RuntimeIdentifier,
    [string] $Project = (Join-Path $PSScriptRoot '../tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj')
)

$ErrorActionPreference = 'Stop'

# These are deliberately overlapping, practical checks for common edits, not
# a replacement for the exhaustive development and package checks in CI.
$areas = [ordered]@{
    brushes = @(
        'AbrBrushImportTests', 'AdvancedBrushEngineTests', 'AllLayerEraserTests', 'AnimeBrushCollectionTests', 'AreaPaintingToolsTests', 'BrushCatalogTests',
        'BrushCurveSvgTests', 'BrushInputContractTests', 'BrushLabPenInputTests', 'BrushLabTests', 'BrushLibraryTests',
        'BrushPaneAutomationSelectionTests', 'BrushPersistenceTests', 'BrushProceduralTests',
        'BrushSizeLayoutTests', 'CloneStampParityTests', 'CustomBrushLibraryParityTests',
        'IndependentBrushPassTests', 'InkDwellTests', 'LayerMaskPenSampleTests', 'PencilBrushParityTests', 'PenPressureTests',
        'PrecisionBrushPresetTests', 'PrecisionBrushPressureTests', 'PrecisionBrushStyleTests',
        'PrecisionSmudgePaneTests', 'PrecisionSmudgeStrokeTests', 'RecolorParityTests',
        'RetouchToolsTests', 'RibbonBrushTests', 'WetPigmentTests'
    )
    selections = @(
        'IllustrationSelectionParityTests', 'PrecisionBucketFillTests', 'PrecisionEffectSelectionTests',
        'PrecisionExpandedToolsTests', 'PrecisionPolygonBucketPaneTests', 'PrecisionPolygonSelectionTests',
        'PrecisionSelectionPaneTests', 'PrecisionSelectionTests', 'PrecisionWandPaneTests',
        'PrecisionWandTests', 'SelectedMeshWarpTests', 'SelectionGesturesTests', 'SelectionOptionsTests',
        'SelectionToolUiTests', 'SelectionTransformTests'
    )
    layers = @(
        'AdvancedLayersParityTests', 'AllLayerEraserTests', 'ClippedCoverageLayerTests', 'CompactInkLayerTests',
        'LayerColorLabelTests', 'LayerFileActionsTests', 'LayerFoldersParityTests', 'LayerMaskTests',
        'LayerMultiSelectionTests', 'LayerOutputParityTests', 'LayerPropertiesTests', 'LayerToolsParityTests',
        'LayerVisibilityEyeTests', 'LayeredPsdTests', 'PrecisionClippingTests', 'PrecisionLayerMaskTests',
        'PrecisionMaskPaneTests', 'VectorLayersParityTests'
    )
    effects = @(
        'CustomPixelFilterTests', 'DenpaResizeSimdTests', 'EffectComparisonTests', 'EffectComputeContextTests',
        'EffectDiscoveryTests', 'EffectPreviewArgbSamplingTests', 'EffectPreviewTests', 'EffectRepeatParityTests',
        'EffectsMenuTests', 'GpuEffectRoutingTests', 'MorphologicalAntialiasTests', 'MotionIllustrationEffectTests', 'PhotoRetouchWorkflowTests',
        'PackedArgbBoxBlurTests', 'PrecisionEffectSelectionTests', 'PrecisionFilterPreviewCoreTests',
        'PrecisionFilterPreviewPaneTests', 'PrecisionPointAdjustmentTests', 'PrecisionPointPreviewTests',
        'SeaUrchinEmphasisLinesTests', 'SpecialEffectsParityTests', 'VulkanBlurBackendTests', 'WarpParityTests'
    )
    animation = @(
        'AnimationProjectTests', 'AnimationVideoExportTests', 'MotionIllustrationEffectTests', 'StudioMotionParityTests'
    )
    imports = @(
        'AbrBrushImportTests', 'FileDropTests', 'FileIntakeTests', 'HighDepthPngTests', 'ImageClipboardTests', 'LayerFileActionsTests',
        'LayeredPsdTests', 'OpenRasterReadValidationTests', 'PaletteTests', 'PortableCodecTests',
        'PrecisionFileIntakeTests', 'PrecisionFileRoutingTests', 'PrecisionPsd16Tests',
        'PrecisionPsdFileRoutingTests', 'TextFontImportSafetyTests', 'WebImageDropUiTests',
        'WebImageImportTests', 'WebImageResponseAccountingTests'
    )
    shapes = @(
        'OriginalShapeGeometryTests', 'SpeechBalloonTailTests', 'VectorLayersParityTests'
    )
    text = @(
        'TextFontImportSafetyTests', 'TextToolParityTests', 'VerticalColumnOrderTests'
    )
    settings = @(
        'CommandMenuIconTests', 'CustomShortcutTests', 'EditorThemeParityTests', 'GraphicsDiagnosticReportTests', 'GraphicsGpuProbeTests',
        'SettingsHubTests', 'StudioLayoutTests', 'StudioProfilesTests', 'UiRendererPreferenceTests',
        'UpdateDeferredNoticeTests', 'UpdateFeedTests', 'UpdateRestartCloseTests', 'UpdateStagingTests',
        'UpdateUiTests', 'UpdaterPreflightPolicyTests', 'WorkspaceDockingTests'
    )
    updates = @(
        'UpdateDeferredNoticeTests', 'UpdateFeedTests', 'UpdateRestartCloseTests', 'UpdateStagingTests',
        'UpdateUiTests', 'UpdaterPreflightPolicyTests'
    )
}

if ($List) {
    $areas.Keys | ForEach-Object { '{0,-12} {1,2} classes' -f $_, $areas[$_].Count }
    'all          Full development suite'
    '-Class       One or more exact class names'
    return
}
if (!$Area -and !$Class) { throw 'Choose -Area or -Class. Use -List to see options.' }

$runAll = $Area -contains 'all'
if ($runAll -and ($Area.Count -ne 1 -or $Class)) { throw '-Area all cannot be combined with other selectors.' }
$classes = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
foreach ($name in $Area) {
    if ($name -eq 'all') { continue }
    if (!$areas.Contains($name)) { throw "Unknown test area '$name'. Use -List to see options." }
    foreach ($entry in $areas[$name]) { $null = $classes.Add("Gmpdt.UiTests.$entry") }
}
foreach ($name in $Class) {
    if ($name -cnotmatch '^[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*$') {
        throw "Invalid class name '$name'. Use a simple or fully qualified class name, not a filter expression."
    }
    if (!$name.Contains('.')) { $name = "Gmpdt.UiTests.$name" }
    $null = $classes.Add($name)
}
# Every test method (including its theory rows) follows its declaring class and
# a dot. This boundary excludes classes such as BrushTestsExtra.
$filter = ($classes | ForEach-Object { "FullyQualifiedName~$_." }) -join '|'
if ($Plan) {
    if ($runAll) { 'Full development suite (no filter).'; return }
    "Selected $($classes.Count) test classes:"
    $classes | ForEach-Object { "  $_" }
    return
}

$Project = (Resolve-Path -LiteralPath $Project).Path
$resultsDir = Join-Path ([IO.Path]::GetTempPath()) ('gmpdt-focused-' + [Guid]::NewGuid().ToString('N'))
$log = Join-Path $resultsDir 'focused.trx'
$null = New-Item -ItemType Directory -Path $resultsDir
try {
    $testArgs = @($Project, '-c', 'Release', '-p:NuGetLockFilePath=packages.candidate.lock.json',
        '--logger', 'trx;LogFileName=focused.trx', '--results-directory', $resultsDir)
    if ($NoBuild) { $testArgs += @('--no-build', '--no-restore') }
    if ($RuntimeIdentifier) { $testArgs += @('--runtime', $RuntimeIdentifier) }
    if (!$runAll) { $testArgs += @('--filter', $filter) }
    & (Join-Path $PSScriptRoot 'test-release-candidate.ps1') -TestArguments $testArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if (!(Test-Path -LiteralPath $log)) { throw 'No test results were written. Verify the test selectors and build.' }
    $settings = [Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $reader = [Xml.XmlReader]::Create($log, $settings)
    try {
        $report = [Xml.XmlDocument]::new()
        $report.XmlResolver = $null
        $report.Load($reader)
    } finally { $reader.Dispose() }
    $results = $report.SelectNodes("//*[local-name()='UnitTestResult']")
    if (!$results.Count) { throw 'No tests matched. Use -List or -Plan to check your selection.' }
    if (!$runAll) {
        $definitions = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
        foreach ($test in $report.SelectNodes("//*[local-name()='UnitTest']/*[local-name()='TestMethod']")) {
            $definitions.Add($test.ParentNode.GetAttribute('id'), $test.GetAttribute('className'))
        }
        $matched = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($result in $results) {
            $id = $result.GetAttribute('testId')
            if (!$definitions.ContainsKey($id) -or !$classes.Contains($definitions[$id])) {
                throw 'The filtered run returned a test outside the selected classes.'
            }
            $null = $matched.Add($definitions[$id])
        }
        $missing = @($classes | Where-Object { !$matched.Contains($_) })
        if ($missing.Count) { throw "No tests matched these classes: $($missing -join ', ')." }
    }
} finally {
    if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log }
    # No recursive deletion: leave any unexpected diagnostic files intact.
    if (!(Get-ChildItem -LiteralPath $resultsDir -Force | Select-Object -First 1)) {
        Remove-Item -LiteralPath $resultsDir
    }
}
