// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AnimeBrushCollectionTests
{
    [Fact]
    public void Original_presets_validate_and_render_42_distinct_nonblank_strokes()
    {
        Assert.Equal(6, AnimeBrushPresets.Collections.Length);
        Assert.All(AnimeBrushPresets.Collections, group => Assert.Equal(7, group.Entries.Length));
        Assert.Equal(42, AnimeBrushPresets.All.Length);
        var names = BrushPreset.Builtins.Select(preset => preset.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var swatches = new HashSet<string>();
        foreach (var preset in AnimeBrushPresets.All)
        {
            Assert.True(names.Add(preset.Name), "Duplicate preset: " + preset.Name);
            Assert.True(CustomBrushLibrary.TryValidate(preset, out _, out string error), preset.Name + ": " + error);
            Assert.False(string.IsNullOrWhiteSpace(AnimeBrushPresets.UseCaseFor(preset)));
            using var bitmap = BrushPresetRaster.RenderPreview(preset);
            var pixels = Px.Get(bitmap);
            Assert.True(pixels.Count(pixel => pixel != -1) > 10, "Too little visible ink: " + preset.Name);
            var hash = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan())));
            Assert.True(swatches.Add(hash), "Identical real stroke: " + preset.Name);
        }

        string output = Environment.GetEnvironmentVariable("GMPDT_ANIME_BRUSH_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
            ExportReviewFiles(output);
    }

    [AvaloniaFact]
    public void New_collections_show_seven_rows_and_MCP_selects_a_builtin_without_an_undo()
    {
        var editor = new MainWindow();
        try
        {
            editor.Show();
            Dispatcher.UIThread.RunJobs();
            using (editor.CaptureRenderedFrame()) { }
            var combo = editor.FindControl<DockPanel>("BrushPane").Children.OfType<ComboBox>().Single();
            var list = editor.FindControl<ListBox>("BrushPaneList");
            var view = editor.FindControl<DocumentView>("View");
            int history = view.Document.HI;
            foreach (var family in AnimeBrushPresets.Collections)
            {
                combo.SelectedItem = family;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(family.Entries.Select(entry => entry.Preset.Name),
                    list.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName));
                var row = Assert.IsType<ListBoxItem>(list.Items[0]);
                list.SelectedItem = row;
                Assert.Same(family.Entries[0].Preset, editor.CurrentBrush);
                Assert.Equal(family.Entries[0].UseCase, ToolTip.GetTip(row));
            }
            var named = AnimeBrushPresets.All[0];
            editor.ExecuteAutomation("select_brush", JsonSerializer.SerializeToElement(new { name = named.Name }));
            Assert.Same(named, editor.CurrentBrush);
            Assert.Same(AnimeBrushPresets.Collections[0], combo.SelectedItem);
            Assert.Equal(history, view.Document.HI);
            Assert.DoesNotContain(editor.CustomBrushPresets, item => ReferenceEquals(item, named));
        }
        finally
        {
            editor.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void ExportReviewFiles(string folder)
    {
        Directory.CreateDirectory(folder);
        var families = AnimeBrushPresets.Collections;
        var groups = families.Select(family => family.Name).ToArray();
        var assignments = families.SelectMany(family => family.Entries.Select(entry => (entry.Preset.Name, Group: family.Name)))
            .ToDictionary(entry => entry.Name, entry => entry.Group, StringComparer.OrdinalIgnoreCase);
        var pack = new BrushPack(1, AnimeBrushPresets.All, new BrushCatalogSettings(1, groups, assignments, []));
        var packPath = Path.Combine(folder, "GMPDT-Anime-VN-Brushes.gmpbrushes");
        File.WriteAllText(packPath, JsonSerializer.Serialize(pack));
        var library = new CustomBrushLibrary(Path.Combine(folder, "validation-library-" + Guid.NewGuid().ToString("N")));
        Assert.Equal(42, BrushCatalog.ImportPack(library, packPath));
        Assert.Equal(42, library.Load().Count());

        using var bitmap = new SKBitmap(900, 1440);
        using var canvas = new SKCanvas(bitmap);
        using var text = new SKPaint { Color = new SKColor(237, 235, 245), IsAntialias = true };
        using var card = new SKPaint { Color = new SKColor(38, 35, 55), IsAntialias = true };
        using var title = new SKFont(SKTypeface.Default, 30);
        using var heading = new SKFont(SKTypeface.Default, 19);
        using var name = new SKFont(SKTypeface.Default, 14);
        canvas.Clear(new SKColor(24, 22, 35));
        canvas.DrawText("GMPDT  |  42 Anime & Visual Novel Brushes", 24, 42, SKTextAlign.Left, title, text);
        for (int i = 0; i < families.Length; i++)
        {
            float x = 24 + i % 2 * 435, y = 62 + i / 2 * 450;
            canvas.DrawRoundRect(x, y, 417, 430, 12, 12, card);
            canvas.DrawText(families[i].Name, x + 14, y + 29, SKTextAlign.Left, heading, text);
            for (int row = 0; row < families[i].Entries.Length; row++)
            {
                var entry = families[i].Entries[row];
                using var sample = BrushPresetRaster.RenderPreview(entry.Preset);
                using var swatch = new SKBitmap(sample.Width, sample.Height);
                int[] pixels = Px.Get(sample);
                for (int j = 0; j < pixels.Length; j++)
                    swatch.SetPixel(j % sample.Width, j / sample.Width, new SKColor(unchecked((uint)pixels[j])));
                float line = y + 49 + row * 51;
                canvas.DrawText(entry.Preset.Name, x + 14, line, SKTextAlign.Left, name, text);
                canvas.DrawBitmap(swatch, x + 14, line + 5);
            }
        }
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(Path.Combine(folder, "GMPDT-Anime-VN-Swatches.png"));
        png.SaveTo(stream);
    }
}
