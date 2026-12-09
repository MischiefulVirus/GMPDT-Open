// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private WrapPanel paintStyleControls = null!;
    private NumericUpDown paintHardness = null!;
    private Button clearPaintTexture = null!;
    private HighDepthPng.PaintTexture? paintTexture;

    private Control CreatePaintStyleControls()
    {
        paintHardness = Number("Precision brush hardness percent", 0, 100, 100, .1m, "0.#####");
        var load = new Button { Content = "Load 16-bit Texture…" };
        AutomationProperties.SetName(load, "Load precision brush texture");
        ToolTip.SetTip(load, "Use a grayscale 16-bit PNG, up to 256 × 256. Whites pass paint; blacks block paint.");
        clearPaintTexture = new Button { Content = "Clear Texture", IsEnabled = false };
        AutomationProperties.SetName(clearPaintTexture, "Clear precision brush texture");
        load.Click += async (_, _) => await LoadPaintTexture();
        clearPaintTexture.Click += (_, _) =>
        {
            paintTexture = null;
            clearPaintTexture.IsEnabled = false;
            status.Text = "Cleared the precision brush texture.";
        };
        var openPreset = new Button { Content = "Open Brush Preset…" };
        var savePreset = new Button { Content = "Save Brush Preset…" };
        openPreset.Click += async (_, _) => await OpenPrecisionBrushPresetAsync();
        savePreset.Click += async (_, _) => await SavePrecisionBrushPresetAsync();
        return paintStyleControls = new WrapPanel
        {
            Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6,
            Children = { Labeled("Hardness %", paintHardness), load, clearPaintTexture, openPreset, savePreset },
        };
    }

    private HighDepthPng.PaintStrokeStyle? MakePaintStrokeStyle()
    {
        var hardness = (ushort)Math.Round((paintHardness.Value ?? 100) * ushort.MaxValue / 100);
        return hardness == ushort.MaxValue && paintTexture == null ? null :
            new HighDepthPng.PaintStrokeStyle(hardness, paintTexture);
    }

    private async Task LoadPaintTexture()
    {
        if (closed || IsBusy) return;
        SetBusy(true);
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a 16-bit grayscale brush texture", AllowMultiple = false,
                FileTypeFilter = new[] { PngType },
            });
            if (closed || files.Count == 0) return;
            using var file = files[0];
            using var input = await file.OpenReadAsync();
            var texture = await Task.Run(() => HighDepthPng.PaintTexture.ReadPng(input));
            if (closed) return;
            paintTexture = texture;
            clearPaintTexture.IsEnabled = true;
            status.Text = $"Loaded {texture.Width} × {texture.Height} precision brush texture.";
        }
        catch (Exception error) when (IsFileError(error))
        {
            if (!closed) status.Text = error.Message;
        }
        finally { if (!closed) SetBusy(false); }
    }
}
