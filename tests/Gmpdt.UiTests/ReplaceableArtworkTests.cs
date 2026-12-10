// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class ReplaceableArtworkTests
{
    private const int Blue = unchecked((int)0xff1a83d9);
    private const int Red = unchecked((int)0xffe52158);

    [AvaloniaFact]
    public async Task Template_Swap_Through_Editor_Leaves_Perspective_And_Layer_Properties_Intact()
    {
        var window = new MainWindow();
        var imagePath = Temp(".png");
        var oraPath = Temp(".ora");
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var view = window.FindControl<DocumentView>("View");
            var doc = view.Document;
            var layer = doc.Active;
            var rectangle = new SD.Rectangle(180, 140, 60, 60);
            var beforeMark = new int[doc.W * doc.H];
            for (int y = rectangle.Top; y < rectangle.Bottom; y++)
                Array.Fill(beforeMark, Red, y * doc.W + rectangle.Left, rectangle.Width);
            Px.Set(layer.Bmp, beforeMark);
            layer.Name = "Cover placeholder";
            layer.Opacity = .75f;
            layer.Blend = BlendMode.Multiply;
            layer.Settings = layer.Settings with { AlphaLock = true, LayerEffect = OuterGlow() };
            layer.RasterMask = Enumerable.Repeat((byte)223, beforeMark.Length).ToArray();
            doc.Commit("Prepare cover", preserveLayerAlpha: false);

            var markMenu = window.FindControl<MenuItem>("MarkArtworkMenu");
            Assert.NotNull(markMenu);
            markMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(ArtworkFrame.FromBounds(rectangle), layer.Settings.Artwork);
            Assert.True(beforeMark.SequenceEqual(Px.Get(layer.Bmp)));

            // The existing four-corner action is what changes template placement.
            view.Fit();
            window.CaptureRenderedFrame();
            window.StartWarp(true);
            Assert.True(window.WarpPress(new SD.PointF(0, 0)));
            window.WarpMove(new SD.PointF(120, 48));
            window.WarpRelease(new SD.PointF(120, 48));
            Assert.True(window.FinishWarp());
            var frame = layer.Settings.Artwork;
            Assert.NotEqual(ArtworkFrame.FromBounds(rectangle), frame);
            Assert.True(frame.IsValid());
            var beforeSwap = Px.Get(layer.Bmp);
            var masked = layer.RasterMask;
            var effects = layer.Settings.LayerEffect;
            var settings = layer.Settings;
            int history = doc.HI;

            WriteImage(imagePath, Blue);
            Assert.True(await window.ReplaceArtworkFromFileAsync(imagePath));
            Assert.Equal(history + 1, doc.HI);
            Assert.Equal("Replace Artwork", doc.Hist[doc.HI].Name);
            Assert.Same(layer, doc.Active);
            Assert.Same(masked, layer.RasterMask);
            Assert.Same(effects, layer.Settings.LayerEffect);
            Assert.Equal(settings, layer.Settings);
            Assert.Equal("Cover placeholder", layer.Name);
            Assert.Equal(.75f, layer.Opacity);
            Assert.Equal(BlendMode.Multiply, layer.Blend);
            var inside = new SD.Point(
                (int)((frame.TopLeft.X + frame.TopRight.X + frame.BottomLeft.X + frame.BottomRight.X) / 4),
                (int)((frame.TopLeft.Y + frame.TopRight.Y + frame.BottomLeft.Y + frame.BottomRight.Y) / 4));
            Assert.Equal(Blue, layer.Bmp.GetPixel(inside.X, inside.Y).ToArgb());
            Assert.Equal(0, layer.Bmp.GetPixel(5, 5).A);

            DocumentIo.Save(doc, oraPath);
            using var reopened = DocumentIo.Open(oraPath);
            Assert.Equal(frame, reopened.Active.Settings.Artwork);
            Assert.Equal(Blue, reopened.Active.Bmp.GetPixel(inside.X, inside.Y).ToArgb());
            Assert.Equal(masked, reopened.Active.RasterMask);
            Assert.Equal(effects.Effect, reopened.Active.Settings.LayerEffect.Effect);
            Assert.Equal(effects.Values, reopened.Active.Settings.LayerEffect.Values);

            doc.Undo();
            Assert.Equal(history, doc.HI);
            Assert.Equal(frame, doc.Active.Settings.Artwork);
            Assert.True(beforeSwap.SequenceEqual(Px.Get(doc.Active.Bmp)));
            doc.Redo();
            Assert.Equal(Blue, doc.Active.Bmp.GetPixel(inside.X, inside.Y).ToArgb());
            Assert.True(window.RemoveArtworkFrame());
            Assert.Null(doc.Active.Settings.Artwork);
            Assert.Equal(Blue, doc.Active.Bmp.GetPixel(inside.X, inside.Y).ToArgb());
            Assert.False(await window.ReplaceArtworkFromFileAsync(imagePath));
        }
        finally
        {
            window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(new { index = 0, discard = true }));
            if (window.IsVisible) window.Close();
            File.Delete(imagePath);
            File.Delete(oraPath);
        }
    }

    [Fact]
    public void Projective_Fill_Crops_Aspect_And_Replaces_Only_The_Destination_Footprint()
    {
        using var wide = Px.Make(6, 2);
        var artwork = new[] { Red, Red, Blue, Blue, Red, Red, Red, Red, Blue, Blue, Red, Red };
        Px.Set(wide, artwork);
        using var destination = Px.Make(8, 8);
        var frame = ArtworkFrame.FromBounds(new SD.Rectangle(2, 3, 2, 2));
        frame.Render(wide, destination);
        Assert.Equal(Blue, destination.GetPixel(2, 3).ToArgb());
        Assert.Equal(Blue, destination.GetPixel(3, 4).ToArgb());
        Assert.Equal(0, destination.GetPixel(4, 4).A);
        Assert.Equal(0, destination.GetPixel(1, 3).A);

        var reversed = frame.Map((x, y) => new ArtworkPoint(8 - x, y));
        Assert.True(reversed.IsValid());
        reversed.Render(wide, destination);
        Assert.Equal(Blue, destination.GetPixel(5, 4).ToArgb());
        Assert.Equal(0, destination.GetPixel(3, 4).A);

        var crossed = frame with { BottomLeft = frame.BottomRight, BottomRight = frame.BottomLeft };
        Assert.False(crossed.IsValid());
        Assert.Throws<ArgumentException>(() => crossed.Render(wide, destination));
    }

    [Fact]
    public void Standard_Whole_Layer_And_Image_Transforms_Move_The_Frame_And_Psd_Cannot_Drop_It()
    {
        using var doc = new Document(20, 10, false);
        doc.Active.Settings = doc.Active.Settings with
        {
            Artwork = ArtworkFrame.FromBounds(new SD.Rectangle(2, 2, 4, 4))
        };
        doc.Commit("Fixture", pixels: false);
        doc.FlipLayer(horizontal: true);
        Assert.Equal(new ArtworkPoint(18, 2), doc.Active.Settings.Artwork.TopLeft);
        doc.Rotate(90);
        Assert.Equal(new ArtworkPoint(8, 18), doc.Active.Settings.Artwork.TopLeft);
        doc.Resize(20, 40);
        Assert.Equal(new ArtworkPoint(16, 36), doc.Active.Settings.Artwork.TopLeft);
        doc.CanvasSize(22, 44, 2, 2);
        Assert.Equal(new ArtworkPoint(18, 40), doc.Active.Settings.Artwork.TopLeft);

        var path = Temp(".psd");
        try
        {
            Assert.Contains("OpenRaster", Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(doc, path)).Message);
            Assert.Contains("OpenRaster", Assert.Throws<NotSupportedException>(() => LayeredPsd.Save(doc, path)).Message);
            Assert.False(File.Exists(path));
        }
        finally { File.Delete(path); }
    }

    private static LiveAdjustment OuterGlow()
    {
        var effect = Fx.FindEffect("Outer Glow");
        return new LiveAdjustment(effect.Key, effect.Ps.Select(parameter => parameter.Def).ToArray());
    }

    private static void WriteImage(string path, int color)
    {
        using var image = Px.Make(4, 4);
        Px.Set(image, Enumerable.Repeat(color, 16).ToArray());
        DocumentIo.Export(image, path);
    }

    private static string Temp(string extension) => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
}
