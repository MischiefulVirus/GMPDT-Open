// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

internal sealed class BrushLabTextureEditor
{
    private BrushMaterial tile;
    private readonly TextBlock description;
    private readonly NumericUpDown scale, strength, depth;
    private readonly ComboBox blend;
    private readonly CheckBox shift;
    private readonly Button remove;

    internal BrushLabTextureEditor(Window owner, BrushPaperTexture initial)
    {
        tile = initial?.Tile;
        description = new TextBlock();
        AutomationProperties.SetName(description, "Loaded paper texture");
        var import = new Button { Content = "Load Texture…" };
        var builtIn = new Button { Content = "Use Subtle Paper" };
        remove = new Button { Content = "Remove Texture" };
        import.Click += async (_, _) =>
        {
            try
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Load paper texture", AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("PNG, BMP, or GIF")
                        { Patterns = new[] { "*.png", "*.bmp", "*.gif" } } },
                });
                if (files.Count == 0) return;
                using var file = files[0];
                if (!owner.IsVisible) return;
                string path = file.TryGetLocalPath() ?? throw new InvalidDataException("Choose a file on this computer.");
                if (!CustomBrushImport.TryReadImageSize(path, out var error)) throw new InvalidDataException(error);
                SetTile(BrushMaterial.FromImage(path));
            }
            catch (Exception ex) when (CustomBrushLibrary.IsBrushFileError(ex))
            {
                if (owner.IsVisible) await Dialogs.Info(owner, "Could not load texture", ex.Message);
            }
        };
        builtIn.Click += (_, _) => SetTile(BuildPaper());
        remove.Click += (_, _) => SetTile(null);

        scale = Number("Paper texture scale", (decimal)(initial?.Scale ?? 1), .25m, 20m, .25m, "0.##");
        strength = Number("Paper texture strength %", (decimal)(initial?.Strength ?? 1) * 100, 0, 100, 1, "0");
        depth = Number("Paper texture minimum depth %", (decimal)(initial?.MinimumDepth ?? 0) * 100, 0, 100, 1, "0");
        blend = new ComboBox { Items = { "Mask", "Multiply", "Overlay" }, SelectedIndex = (int)(initial?.Blend ?? BrushTextureBlend.Mask) };
        AutomationProperties.SetName(blend, "Paper texture blend");
        shift = new CheckBox { Content = "Shift pattern for each stroke", IsChecked = initial?.RandomOffset == true };
        var wrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { import, builtIn, remove } };
        Content = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(0, 0, 8, 0),
            Children =
            {
                new TextBlock { Text = "Tile an image through each stroke. Mask changes coverage; Multiply and Overlay change the paint color.",
                    TextWrapping = TextWrapping.Wrap },
                wrap, description, new TextBlock { Text = "Texture blend" }, blend,
                new TextBlock { Text = "Scale (canvas pixels per texture pixel)" }, scale,
                new TextBlock { Text = "Texture strength (%)" }, strength,
                new TextBlock { Text = "Minimum coverage in Mask mode (%)" }, depth, shift,
            },
        };
        scale.ValueChanged += (_, _) => Changed?.Invoke();
        strength.ValueChanged += (_, _) => Changed?.Invoke();
        depth.ValueChanged += (_, _) => Changed?.Invoke();
        blend.SelectionChanged += (_, _) => { UpdateControls(); Changed?.Invoke(); };
        shift.IsCheckedChanged += (_, _) => Changed?.Invoke();
        UpdateControls();
    }

    internal Control Content { get; }
    internal event Action Changed;

    internal BrushPaperTexture Read() => tile == null ? null : new BrushPaperTexture(tile,
        (float)(scale.Value ?? 1), (float)(strength.Value ?? 100) / 100, (float)(depth.Value ?? 0) / 100,
        (BrushTextureBlend)Math.Clamp(blend.SelectedIndex, 0, 2), shift.IsChecked == true);

    private void SetTile(BrushMaterial material)
    {
        tile = material;
        UpdateControls();
        Changed?.Invoke();
    }

    private void UpdateControls()
    {
        bool hasTile = tile != null;
        description.Text = hasTile ? $"Texture loaded ({tile.Width} × {tile.Height})" : "No paper texture";
        remove.IsEnabled = scale.IsEnabled = strength.IsEnabled = blend.IsEnabled = shift.IsEnabled = hasTile;
        depth.IsEnabled = hasTile && blend.SelectedIndex == (int)BrushTextureBlend.Mask;
    }

    private static NumericUpDown Number(string name, decimal value, decimal min, decimal max, decimal step, string format)
    {
        var field = new NumericUpDown { Value = value, Minimum = min, Maximum = max, Increment = step,
            FormatString = format, ClipValueToMinMax = true, Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(field, name);
        return field;
    }

    private static BrushMaterial BuildPaper()
    {
        const int size = 32;
        var bytes = new byte[size * size * 4];
        uint seed = 0x384ace2f;
        for (int i = 0; i < size * size; i++)
        {
            seed = unchecked(seed * 1664525u + 1013904223u);
            byte gray = (byte)(160 + (seed >> 24) * 95 / 255);
            bytes[i * 4] = bytes[i * 4 + 1] = bytes[i * 4 + 2] = gray;
            bytes[i * 4 + 3] = 255;
        }
        return new BrushMaterial(size, size, bytes);
    }
}
