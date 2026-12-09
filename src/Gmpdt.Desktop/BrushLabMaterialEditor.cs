// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

/// <summary>Edits a private copy of a brush's material list until the whole Lab is accepted.</summary>
internal sealed class BrushLabMaterialEditor
{
    private readonly Window owner;
    private readonly List<BrushMaterial> materials;
    private readonly ListBox list;
    private readonly ComboBox order;
    private readonly CheckBox tint;
    private readonly Button add, remove, up, down, fromLayer, fromMerged;
    private bool reading;

    internal BrushLabMaterialEditor(Window owner, BrushMaterial[] initial, BrushMaterialOrder selection,
        Func<bool, BrushMaterial> capture = null)
    {
        this.owner = owner;
        materials = new List<BrushMaterial>(initial ?? Array.Empty<BrushMaterial>());
        list = new ListBox { MinHeight = 130 };
        AutomationProperties.SetName(list, "Brush materials");
        order = new ComboBox { Items = { "Sequential", "Seeded random" }, SelectedIndex = (int)selection, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(order, "Material order");
        tint = new CheckBox { Content = "Tint selected tip with brush color" };
        AutomationProperties.SetName(tint, "Tint selected tip with brush color");
        add = new Button { Content = "Add image…" };
        remove = new Button { Content = "Remove" };
        up = new Button { Content = "Earlier" };
        down = new Button { Content = "Later" };
        var actions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { remove, up, down } };
        var addActions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { add } };
        if (capture != null)
        {
            fromLayer = new Button { Content = "Use active layer" };
            fromMerged = new Button { Content = "Use merged canvas" };
            addActions.Children.Add(fromLayer);
            addActions.Children.Add(fromMerged);
            fromLayer.Click += async (_, _) => await CaptureCurrent(false);
            fromMerged.Click += async (_, _) => await CaptureCurrent(true);
        }

        async System.Threading.Tasks.Task CaptureCurrent(bool merged)
        {
            if (materials.Count >= BrushMaterial.MaxCount) return;
            try
            {
                var material = capture(merged);
                materials.Add(material);
                Refresh(materials.Count - 1);
                Changed?.Invoke();
            }
            catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
            {
                if (owner.IsVisible) await Dialogs.Info(owner, "Could not capture material", error.Message);
            }
        }

        Content = new StackPanel
        {
            Margin = new Thickness(0, 0, 8, 0), Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Image tips use their own colors and transparency unless tinted. Up to eight tips can cycle or be chosen in seeded random order.", TextWrapping = TextWrapping.Wrap },
                addActions, list, actions, tint, new TextBlock { Text = "Tip order" }, order,
            },
        };
        list.SelectionChanged += (_, _) => Synchronize();
        order.SelectionChanged += (_, _) => Changed?.Invoke();
        tint.IsCheckedChanged += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (reading || !IsIndex(index)) return;
            materials[index] = materials[index] with { Tint = tint.IsChecked == true };
            Refresh(index);
            Changed?.Invoke();
        };
        add.Click += async (_, _) =>
        {
            try
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Choose material images",
                    AllowMultiple = true,
                    FileTypeFilter = new[] { new FilePickerFileType("PNG, BMP, GIF, or path-only SVG")
                        { Patterns = new[] { "*.png", "*.bmp", "*.gif", "*.svg" } } },
                });
                if (!owner.IsVisible) return;
                foreach (var file in files)
                {
                    using (file)
                    {
                        if (materials.Count >= BrushMaterial.MaxCount) continue;
                        string path = file.TryGetLocalPath();
                        if (path == null) throw new InvalidDataException("Choose an image stored on this computer.");
                        if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
                            materials.Add(SvgBrushTipImport.Load(path));
                        else
                        {
                            if (!CustomBrushImport.TryReadImageSize(path, out var error)) throw new InvalidDataException(error);
                            materials.Add(BrushMaterial.FromImage(path));
                        }
                    }
                }
            }
            catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
            {
                if (owner.IsVisible) await Dialogs.Info(owner, "Could not load material", error.Message);
            }
            finally
            {
                if (owner.IsVisible) { Refresh(materials.Count - 1); Changed?.Invoke(); }
            }
        };
        remove.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (!IsIndex(index)) return;
            materials.RemoveAt(index);
            Refresh(Math.Min(index, materials.Count - 1));
            Changed?.Invoke();
        };
        up.Click += (_, _) => Reorder(-1);
        down.Click += (_, _) => Reorder(1);
        Refresh(materials.Count == 0 ? -1 : 0);
    }

    internal event Action Changed;
    internal Control Content { get; }
    internal BrushMaterial[] Read() => materials.Count == 0 ? null : materials.ToArray();
    internal BrushMaterialOrder Order => order.SelectedIndex == 1 ? BrushMaterialOrder.SeededRandom : BrushMaterialOrder.Sequential;

    // Downsample a bounded region directly into straight-RGBA material pixels. Treat
    // alpha as coverage while mixing RGB, so transparent pixels cannot add dark fringes.
    internal static unsafe BrushMaterial Capture(Document document, bool merged)
    {
        if (document == null) throw new InvalidDataException("Open a canvas first.");
        var region = document.SelBounds();
        if (region.IsEmpty) throw new InvalidDataException("The selection is empty.");
        if ((long)region.Width * region.Height > 16_777_216)
            throw new InvalidDataException("Select a smaller part of the canvas to make a material.");

        var layer = document.Active;
        if (!merged && layer.Settings.Adjustment != null)
            throw new InvalidDataException("Choose a pixel layer or use the merged canvas.");

        var source = merged ? document.Composite() : layer.Bmp;
        int width = Math.Max(1, (int)Math.Round(region.Width * Math.Min(1d, BrushMaterial.MaxSize / (double)Math.Max(region.Width, region.Height))));
        int height = Math.Max(1, (int)Math.Round(region.Height * Math.Min(1d, BrushMaterial.MaxSize / (double)Math.Max(region.Width, region.Height))));
        var output = new byte[width * height * 4];
        var selected = document.Mask;
        var mask = !merged && layer.HasEnabledRasterMask ? layer.RasterMask : null;
        bool drawn = false;
        var pixels = source.LockBits(region, SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x)
            {
                int left = x * region.Width / width, right = (x + 1) * region.Width / width;
                int top = y * region.Height / height, bottom = (y + 1) * region.Height / height;
                int samples = (right - left) * (bottom - top);
                long sumR = 0, sumG = 0, sumB = 0, sumA = 0;
                for (int sy = top; sy < bottom; ++sy)
                {
                    var row = (int*)((byte*)pixels.Scan0 + (long)sy * pixels.Stride);
                    for (int sx = left; sx < right; ++sx)
                    {
                        int color = row[sx], alpha = color >>> 24;
                        int index = (region.Y + sy) * document.W + region.X + sx;
                        if (selected != null) alpha = (alpha * selected[index] + 127) / 255;
                        if (mask != null) alpha = (alpha * mask[index] + 127) / 255;
                        sumA += alpha;
                        sumR += ((color >> 16) & 255) * alpha;
                        sumG += ((color >> 8) & 255) * alpha;
                        sumB += (color & 255) * alpha;
                    }
                }

                if (sumA == 0) continue;
                int i = (y * width + x) * 4;
                output[i] = (byte)((sumR + sumA / 2) / sumA);
                output[i + 1] = (byte)((sumG + sumA / 2) / sumA);
                output[i + 2] = (byte)((sumB + sumA / 2) / sumA);
                output[i + 3] = (byte)((sumA + samples / 2) / samples);
                drawn |= output[i + 3] != 0;
            }
        }
        finally { source.UnlockBits(pixels); }

        if (!drawn) throw new InvalidDataException("No visible pixels were found in the selected area.");
        return new BrushMaterial(width, height, output);
    }

    private bool IsIndex(int index) => index >= 0 && index < materials.Count;

    private void Refresh(int index)
    {
        list.Items.Clear();
        for (int i = 0; i < materials.Count; ++i)
        {
            var material = materials[i];
            string vector = material.VectorTip != null ? "SVG · " : "";
            list.Items.Add($"{i + 1}. {vector}{material.Width} × {material.Height} {(material.Tint ? "tinted" : "full color")}");
        }
        list.SelectedIndex = index;
        Synchronize();
    }

    private void Synchronize()
    {
        int index = list.SelectedIndex;
        reading = true;
        try
        {
            tint.IsEnabled = remove.IsEnabled = IsIndex(index);
            tint.IsChecked = IsIndex(index) && materials[index].Tint;
            add.IsEnabled = materials.Count < BrushMaterial.MaxCount;
            if (fromLayer != null) fromLayer.IsEnabled = fromMerged.IsEnabled = add.IsEnabled;
            up.IsEnabled = IsIndex(index) && index > 0;
            down.IsEnabled = IsIndex(index) && index < materials.Count - 1;
        }
        finally { reading = false; }
    }

    private void Reorder(int increment)
    {
        int from = list.SelectedIndex, to = from + increment;
        if (!IsIndex(from) || !IsIndex(to)) return;
        (materials[from], materials[to]) = (materials[to], materials[from]);
        Refresh(to);
        Changed?.Invoke();
    }
}
