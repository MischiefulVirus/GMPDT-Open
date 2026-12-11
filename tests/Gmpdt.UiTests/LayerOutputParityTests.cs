// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerOutputParityTests
{
    [Fact]
    public void LayerFilenamesArePortableAndUseTheOriginalLengthAndFallback()
    {
        Assert.Equal("a_b_c_d_e_f_g_h_i_j", MainWindow.LayerOutputFileStem(" a<b>c:d\"e/f\\g|h?i*j... "));
        Assert.Equal("Layer", MainWindow.LayerOutputFileStem(" ... "));
        Assert.Equal("Layer", MainWindow.LayerOutputFileStem(null));
        Assert.Equal("_CON", MainWindow.LayerOutputFileStem("CON"));
        Assert.Equal(new string('a', 96), MainWindow.LayerOutputFileStem(new string('a', 97)));
        Assert.Equal(new string('a', 95), MainWindow.LayerOutputFileStem(new string('a', 95) + "🖌"));
    }

    [Fact]
    public void ExportAllUsesRawPixelsSkipsAdjustmentsAndNeverOverwritesCollisions()
    {
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-layer-output-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using var doc = new Document(4, 3, false);
            var first = doc.Active;
            first.Name = "First";
            first.Bmp.SetPixel(1, 1, SD.Color.Red);
            first.Dirty = true;

            var adjust = new Layer(doc.W, doc.H, "Do not export");
            adjust.Settings = adjust.Settings with { Adjustment = new LiveAdjustment("Color Balance", Fx.FindEffect("Color Balance").Ps.Select(parameter => parameter.Def).ToArray()) };
            doc.Layers.Add(adjust);

            var raster = new Layer(doc.W, doc.H, "Hidden/Raster") { Visible = false, Opacity = 0f };
            raster.Bmp.SetPixel(2, 1, SD.Color.Lime);
            doc.Layers.Add(raster);
            doc.Cur = 2;
            doc.Commit("Fixture state");
            doc.MarkSaved();
            int before = doc.HI;

            var original = Path.Combine(directory, "01 First.png");
            File.WriteAllText(original, "do not overwrite");
            Directory.CreateDirectory(Path.Combine(directory, "01 First (2).png"));
            var result = MainWindow.ExportLayerOutput(doc, directory);

            Assert.Equal(new[] { "01 First (3).png", "02 Hidden_Raster.png" }, result.Select(Path.GetFileName));
            Assert.Equal("do not overwrite", File.ReadAllText(original));
            using var img1 = new SD.Bitmap(result[0]);
            using var img2 = new SD.Bitmap(result[1]);
            Assert.Equal(SD.Color.Red.ToArgb(), img1.GetPixel(1, 1).ToArgb());
            Assert.Equal(0, img2.GetPixel(1, 1).A);
            Assert.Equal(SD.Color.Lime.ToArgb(), img2.GetPixel(2, 1).ToArgb());
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
            Assert.Equal(before, doc.HI);
            Assert.False(doc.Dirty);
            Assert.Same(raster, doc.Active);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [AvaloniaTheory]
    [InlineData(0)] // Cancel.
    [InlineData(1)] // Replace.
    [InlineData(2)] // The source layer changes before confirmation.
    public async Task ActiveLayerExportConfirmsTheFinalPngPath(int response)
    {
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-active-layer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View").Document;
            var layer = document.Active;
            layer.Bmp.SetPixel(1, 1, SD.Color.Red);
            string stem = Path.Combine(directory, "layer");
            string path = stem + ".png";
            byte[] previous = { 1, 2, 3 };
            File.WriteAllBytes(path, previous);

            var export = window.ExportPickedActiveLayerAsync(document, layer, stem);
            try
            {
                var prompt = Assert.Single(window.OwnedWindows);
                Assert.Equal("Replace existing layer PNG?", prompt.Title);
                Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("layer.png", StringComparison.Ordinal) == true);
                Assert.Equal(previous, File.ReadAllBytes(path));
                if (response == 2)
                {
                    document.Layers.Add(new Layer(document.W, document.H, "Other layer"));
                    document.Cur = document.Layers.Count - 1;
                }
                var choice = Assert.Single(prompt.GetVisualDescendants().OfType<Button>(),
                    button => Equals(button.Content, response == 0 ? "Cancel" : "OK"));
                choice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally
            {
                foreach (var prompt in window.OwnedWindows.ToArray()) prompt.Close();
                await export;
            }

            Assert.False(File.Exists(stem));
            if (response == 1)
            {
                using var saved = new SD.Bitmap(path);
                Assert.Equal(SD.Color.Red.ToArgb(), saved.GetPixel(1, 1).ToArgb());
            }
            else Assert.Equal(previous, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFileSystemEntries(directory));
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ActiveLayerExportCreatesANewPngWithoutAReplacePrompt()
    {
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-new-layer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View").Document;
            string stem = Path.Combine(directory, "new-layer");
            var export = window.ExportPickedActiveLayerAsync(document, document.Active, stem);
            Assert.Empty(window.OwnedWindows);
            await export;
            using var saved = new SD.Bitmap(stem + ".png");
            Assert.Equal((document.W, document.H), (saved.Width, saved.Height));
            Assert.Equal(stem + ".png", Assert.Single(Directory.GetFileSystemEntries(directory)));
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ScreentoneRendersStaggeredDotsWithSelectionAndOnlyOneUndo()
    {
        using var doc = new Document(24, 24, true);
        var mask = Enumerable.Repeat((byte)255, doc.W * doc.H).ToArray();
        mask[8 * doc.W + 4] = 128;
        mask[8 * doc.W + 12] = 0;
        doc.Mask = mask;
        doc.Commit("Fixture selection", false, selectionOnly: true);
        int before = doc.HI;

        MainWindow.InsertScreentoneLayer(doc, SD.Color.Red, 8, 50);

        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal("Screentone", doc.Active.Name);
        Assert.Equal(before + 1, doc.HI);
        Assert.Equal("Add Screentone Layer", doc.Hist[doc.HI].Name);
        Assert.Equal(255, doc.Active.Bmp.GetPixel(8, 0).A);
        Assert.Equal(0, doc.Active.Bmp.GetPixel(8, 8).A);
        Assert.Equal(128, doc.Active.Bmp.GetPixel(4, 8).A);
        Assert.Equal(0, doc.Active.Bmp.GetPixel(12, 8).A);
        Assert.Equal(SD.Color.White.ToArgb(), doc.Layers[0].Bmp.GetPixel(4, 8).ToArgb());
        doc.Undo();
        Assert.Single(doc.Layers);
        Assert.Equal(mask, doc.Mask);
        Assert.Equal(before, doc.HI);
    }

    [AvaloniaFact]
    public async Task ScreentoneDialogShowsOriginalOptionsAndCancelsWithoutAnEdit()
    {
        var owner = new MainWindow();
        owner.Show();
        try
        {
            var doc = owner.FindControl<DocumentView>("View").Document;
            int before = doc.HI;
            var pending = owner.AddScreentoneLayerAsync();
            var dialog = Assert.Single(owner.OwnedWindows);
            Assert.Equal("Screentone layer", dialog.Title);

            NumericUpDown Find(string name) => Assert.Single(dialog.GetVisualDescendants()
                .OfType<NumericUpDown>().Where(field => AutomationProperties.GetName(field) == name));

            var spacing = Find("Spacing");
            var size = Find("Dot size %");
            Assert.Equal((12m, 2m, 128m), (spacing.Value!.Value, spacing.Minimum, spacing.Maximum));
            Assert.Equal((40m, 5m, 100m), (size.Value!.Value, size.Minimum, size.Maximum));
            var cancel = Assert.Single(dialog.GetVisualDescendants().OfType<Button>().Where(button =>
                Equals(button.Content, "Cancel")));
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending;

            Assert.Single(doc.Layers);
            Assert.Equal(before, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { owner.Close(); }
    }
}
