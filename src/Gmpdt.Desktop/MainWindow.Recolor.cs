// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed record RecolorStroke(Document Document, Layer Layer, IPointer Pointer, bool Right,
            DrawingRulerStroke Ruler, BrushPresetRaster[] Rasters)
        {
            public SD.PointF Filtered;
        }

        private RecolorStroke recolorStroke;
        private ComboBox recolorPreset;
        private NumericUpDown recolorHardness;
        private NumericUpDown recolorSpacing;
        private CheckBox recolorSmooth;
        private ComboBox recolorFill;
        private ComboBox recolorSelection;
        private bool syncingRecolorOptions;
        private static readonly SD2D.HatchStyle[] RecolorHatches = Enum.GetValues<SD2D.HatchStyle>()
            .Distinct().Where(style => (int)style is >= 0 and <= 52).ToArray();

        private void SetRecolorOptionsVisible(bool shown)
        {
            var host = this.FindControl<ContentControl>("RecolorOptionsHost");
            if (host == null) return;
            if (shown)
            {
                if (host.Content == null) host.Content = BuildRecolorOptions();
                syncingRecolorOptions = true;
                try
                {
                    int nextPreset = Array.IndexOf(BrushPreset.Builtins, brushPreset);
                    if (recolorPreset.SelectedIndex != nextPreset)
                    {
                        recolorPreset.SelectedIndex = nextPreset;
                        recolorSpacing.Value = Math.Max(1, brushPreset.DefaultSpacing);
                    }
                    recolorHardness.Value = (decimal)brushHardness;
                    recolorSmooth.IsChecked = this.FindControl<ToggleButton>("BrushSmoothing")?.IsChecked != false;
                }
                finally { syncingRecolorOptions = false; }
            }
            host.IsVisible = shown;
        }

        private Control BuildRecolorOptions()
        {
            recolorPreset = RecolorCombo("Brush presets", BrushPreset.Builtins.Select(preset => preset.Name).ToArray(), 126);
            recolorHardness = RecolorNumber("Hardness", 0, 100, 75);
            recolorSpacing = RecolorNumber("Spacing", 1, 400, 1);
            recolorSmooth = new CheckBox { Content = "Smooth stroke", IsChecked = true };
            recolorFill = RecolorCombo("Fill", new[] { "Solid color" }.Concat(RecolorHatches.Select(hatch => hatch.ToString())).ToArray(), 150);
            recolorSelection = RecolorCombo("Selection coverage", new[] { "Smooth selection", "Pixel selection" }, 150);
            var blend = RecolorCombo("Brush blending", Enum.GetNames<BlendMode>().Concat(new[] { "Overwrite" }).ToArray(), 150);
            ToolTip.SetTip(blend, "Recolor preserves the target alpha and does not use the brush blend mode.");

            recolorPreset.SelectionChanged += (_, _) =>
            {
                int i = recolorPreset.SelectedIndex;
                if (syncingRecolorOptions || i < 0) return;
                brushPreset = BrushPreset.Builtins[i];
                if (brushPreset.DefaultSize >= .25f && this.FindControl<NumericUpDown>("BrushSize") is { } size)
                    size.Value = Math.Clamp((decimal)brushPreset.DefaultSize, size.Minimum, size.Maximum);
                if (brushPreset.DefaultHardness >= 0) recolorHardness.Value = brushPreset.DefaultHardness;
                recolorSpacing.Value = Math.Max(1, brushPreset.DefaultSpacing);
                if (brushCollectionBox != null)
                {
                    syncingBrushList = true;
                    try { brushCollectionBox.SelectedIndex = i >= OtherBrushesStart ? 1 : 0; }
                    finally { syncingBrushList = false; }
                    RebuildBrushList(this.FindControl<ListBox>("BrushPaneList"));
                }
            };
            recolorHardness.ValueChanged += (_, _) =>
            {
                if (!syncingRecolorOptions) brushHardness = (double)(recolorHardness.Value ?? 75);
            };
            recolorSmooth.IsCheckedChanged += (_, _) =>
            {
                if (!syncingRecolorOptions && this.FindControl<ToggleButton>("BrushSmoothing") is { } smooth)
                    smooth.IsChecked = recolorSmooth.IsChecked;
            };
            Control Field(string text, Control input) => new StackPanel()
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { new TextBlock { Text = text, MinWidth = 74, VerticalAlignment = VerticalAlignment.Center }, input },
            };
            var details = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    Field("Hardness %", recolorHardness), Field("Spacing %", recolorSpacing),
                    Field("Fill", recolorFill), Field("Blend", blend),
                    Field("Selection", recolorSelection), recolorSmooth,
                },
            };
            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 3,
                Children = { recolorPreset, new Button { Content = "Brush options…", Flyout = new Flyout { Content = details } } },
            };
        }

        private static NumericUpDown RecolorNumber(string name, int min, int max, int value)
        {
            var control = new NumericUpDown { Minimum = min, Maximum = max, Value = value, Width = 85,
                ClipValueToMinMax = true, Increment = 1, FormatString = "0" };
            AutomationProperties.SetName(control, name);
            return control;
        }

        private static ComboBox RecolorCombo(string name, string[] items, int width)
        {
            var control = new ComboBox { ItemsSource = items, SelectedIndex = 0, Width = width };
            AutomationProperties.SetName(control, name);
            return control;
        }

        private void BeginRecolor(PointerPressedEventArgs e, SD.PointF at)
        {
            if (doc == null || recolorStroke != null) return;
            if (doc.Active.Settings.Adjustment != null)
            {
                _ = Dialogs.Info(this, "Adjustment layer", "Edit this layer's adjustment settings, or choose a raster layer.");
                return;
            }
            bool right = e.GetCurrentPoint(view).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
            var document = doc;
            var layer = document.Active;
            var source = right ? secondary : primary;
            var target = right ? primary : secondary;
            int hatch = recolorFill?.SelectedIndex ?? 0;
            var options = new BrushPresetRaster.RecolorOptions(FloodTolerance, document.Mask,
                recolorSelection?.SelectedIndex == 1, (int)(recolorSpacing?.Value ?? 1),
                hatch > 0 ? RecolorHatches[hatch - 1] : null, document.Touch);
            var ruler = CreateDrawingRulerStroke(at);
            var rasters = new BrushPresetRaster[ruler.Passes];
            for (int i = 0; i < rasters.Length; i++)
                rasters[i] = new BrushPresetRaster(layer.Bmp, document.W, document.H, BrushPreset.Builtins[0],
                    source, target, brushSize, brushHardness, 1,
                    this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true, options);
            recolorStroke = new RecolorStroke(document, layer, e.Pointer, right, ruler, rasters) { Filtered = at };
            e.Pointer.Capture(view);
            AddRecolorPoint(recolorStroke, at);
            view.RefreshFromDocument();
        }

        private bool MoveRecolor(PointerEventArgs e, SD.PointF at)
        {
            if (recolorStroke is not { } stroke || !ReferenceEquals(stroke.Pointer, e.Pointer)) return false;
            var pointer = e.GetCurrentPoint(view).Properties;
            if (!(stroke.Right ? pointer.IsRightButtonPressed : pointer.IsLeftButtonPressed)) return false;
            if (RecolorTargetCurrent(stroke))
            {
                stroke.Filtered = BrushFilterPoint(stroke.Filtered, at, brushPreset, recolorSmooth?.IsChecked != false);
                AddRecolorPoint(stroke, stroke.Filtered);
                view.RefreshFromDocument();
            }
            return true;
        }

        private bool ReleaseRecolor(PointerReleasedEventArgs e, SD.PointF at)
        {
            if (recolorStroke is not { } stroke || !ReferenceEquals(stroke.Pointer, e.Pointer)) return false;
            var expected = stroke.Right ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased;
            if (e.GetCurrentPoint(view).Properties.PointerUpdateKind != expected) return false;
            if (RecolorTargetCurrent(stroke)) AddRecolorPoint(stroke, at);
            FinishRecolor();
            return true;
        }

        private void FinishRecolor()
        {
            if (recolorStroke is not { } stroke) return;
            recolorStroke = null;
            if (RecolorTargetCurrent(stroke) && stroke.Rasters.Any(raster => raster.Modified))
                stroke.Document.Commit("Recolor", preserveLayerAlpha: false, brushRegionsTracked: true);
            if (ReferenceEquals(stroke.Pointer.Captured, view)) stroke.Pointer.Capture(null);
            view.Refresh();
        }

        private static void AddRecolorPoint(RecolorStroke stroke, SD.PointF raw)
        {
            var main = stroke.Ruler.Point(raw, 0);
            stroke.Rasters[0].Add(main);
            for (int i = 1; i < stroke.Rasters.Length; i++)
            {
                var point = stroke.Ruler.Point(raw, i);
                if (point != main) stroke.Rasters[i].Add(point);
            }
        }

        private bool RecolorTargetCurrent(RecolorStroke stroke) =>
            ReferenceEquals(doc, stroke.Document) && ReferenceEquals(doc.Active, stroke.Layer);
    }
}
