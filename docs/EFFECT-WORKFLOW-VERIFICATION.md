# Verify Find Effects on a candidate build

Use the [Afterimage starter](user-guide/examples/afterimage-starter.ora) or a
disposable raster image. The [effects guide](user-guide/layers-and-effects.md#find-and-compare-effects)
covers the normal workflow. Test the exact source checkout or extracted
candidate you intend to report, rather than a different installed release.

## Five-minute desktop check

1. Open a working copy and select a visible raster layer. Open **Effects →
   Find Effects…**, search for `invert`, and filter to **Adjustments**.
2. Select **Invert Colors**. If it isn't already saved, choose **Add Favorite**.
   Close and reopen the finder, turn on **Favorites only**, and confirm it is
   listed. To check persistence, reopen the editor with the same settings
   profile. Remove the test favorite afterward if you added it for this check.
3. Press **Enter** from the search box or result. The inverted canvas should
   preview without an edit. **Tab** to **Show original (before)**, press
   **Space** to switch in both directions, and choose **Cancel**. The original
   pixels, document's saved/unsaved state, and undo history should be unchanged.
4. Reopen the finder and preview **Vignette** on the same layer. While showing
   the original, change one slider and wait for the preview to be ready. Clear
   the checkbox to see the new result, turn it back on, then **Apply**. The
   canvas should show the effect with the new setting. **Ctrl+Z** should restore
   the original in one step.

## Run the focused headless tests

From the tested source checkout, using the [.NET SDK in global.json](../global.json):

```text
git rev-parse HEAD
git status --short
dotnet --version
dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release -p:EnableMagickCodecs=false --filter "FullyQualifiedName~EffectDiscoveryTests|FullyQualifiedName~EffectComparisonTests|FullyQualifiedName~EffectPreviewTests|FullyQualifiedName~EffectRepeatParityTests" --logger trx --results-directory artifacts/effect-workflow
```

This is a focused check using the portable codec profile and a headless window.
Record any source changes as well as the commit: a dirty checkout cannot certify
a clean archive built from that commit. If you modify flags, report the actual
command.

## Share a useful result

Include the full commit or GitHub Actions run and exact candidate archive, OS
and architecture, and the display backend if known (e.g., Wayland, X11, or
headless). Say which steps passed and where a failure first appeared. If you ran
the tests, include the pass/fail/skip totals and optionally the `.trx` log. A Before
and After screenshot of the starter file can help explain a visual issue.

Label headless tests, desktop checks, and packaged runs separately. A passing
headless test does not establish native window behavior, package startup, GPU
execution, or performance.
