// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PaintClone;
using SkiaSharp;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class DocumentViewSurfaceCopyTests
{
    [AvaloniaTheory]
    [InlineData(256, 256, 47, 47)]
    [InlineData(256, 128, 47, 24)]
    [InlineData(128, 256, 24, 47)]
    public void LayerThumbnailFitsArtworkWithoutPadding(int width, int height, int previewWidth, int previewHeight)
    {
        using var source = Px.Make(width, height);
        using (var graphics = SD.Graphics.FromImage(source))
            graphics.Clear(SD.Color.Red);
        using var thumbnail = MainWindow.CreateLayerThumbnail(source);
        using var encoded = new MemoryStream();
        thumbnail.Save(encoded, PngBitmapEncoderOptions.Default);
        using var pixels = SKBitmap.Decode(encoded.ToArray());

        Assert.Equal(previewWidth, pixels.Width);
        Assert.Equal(previewHeight, pixels.Height);
        Assert.Equal(SKColors.Red, pixels.GetPixel(0, 0));
        Assert.Equal(SKColors.Red, pixels.GetPixel(previewWidth - 1, previewHeight - 1));
    }

    [AvaloniaFact]
    public void OverviewWeightsAlphaAndUpdatesOnlyDamagedBlocksIncludingPartialEdges()
    {
        using var source = Px.Make(5, 5);
        var pixels = Enumerable.Repeat(0x0000ff00, 25).ToArray();
        pixels[0] = unchecked((int)0xffff0000);
        pixels[24] = unchecked((int)0xff123456);
        Px.Set(source, pixels);
        using var full = new WriteableBitmap(new PixelSize(5, 5), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var overview = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        DocumentView.CopyToSurface(full, source);
        DocumentView.UpdateOverview(full, overview, new SD.Rectangle(0, 0, 5, 5));
        Assert.Equal(new[] { 0x10100000, 0, 0, pixels[24] }, ReadRows(overview, 2, 2));
        Assert.Equal(pixels, ReadRows(full, 5, 5));

        pixels[0] = pixels[19] = unchecked((int)0xff0000ff);
        Px.Set(source, pixels);
        DocumentView.CopyToSurface(full, source);
        DocumentView.UpdateOverview(full, overview, new SD.Rectangle(4, 3, 1, 1));
        Assert.Equal(new[] { 0x10100000, 0x40000040, 0, pixels[24] }, ReadRows(overview, 2, 2));
    }

    [Fact]
    public void OverviewRequiresVisibleSourceAreaAndPhysicalMinification()
    {
        var image = new Rect(-600, -600, 2400, 2400);
        var viewport = new Size(744, 670);
        Assert.True(DocumentView.UseOverview(image, viewport, .19, 1));
        Assert.False(DocumentView.UseOverview(image, viewport, .228, 1));
        Assert.False(DocumentView.UseOverview(image, viewport, .19, 1.5));
        Assert.True(DocumentView.UseOverview(image, viewport, .125, 2));
        Assert.False(DocumentView.UseOverview(new Rect(710, 0, 2400, 2400), viewport, .1, 1));
        Assert.False(DocumentView.UseOverview(new Rect(0, 0, 204.8, 204.8), viewport, .1, 1));
    }

    [AvaloniaFact]
    public void OverviewSleepsAcrossCropsAndCatchesUpBeforePresentation()
    {
        using var doc = new Document(3300, 3300, white: true);
        var view = new DocumentView { Document = doc };
        var field = typeof(DocumentView).GetField("overview",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        WriteableBitmap Cache() => (WriteableBitmap)field!.GetValue(view);
        var window = new Window { Width = 400, Height = 400, Content = view };
        view.RestoreViewport((.5, -625, -625));
        window.Show();
        try
        {
            using (Capture(window)) { }
            Assert.Null(Cache());
            var anchor = new Point(200, 200);
            view.ZoomAt(anchor, .2);
            using (Capture(window)) { }
            var cached = Assert.IsType<WriteableBitmap>(Cache());
            var initial = ReadRows(cached, 825, 825);
            view.ZoomAt(anchor, 10);
            using (Capture(window)) { }
            var rect = new SD.Rectangle(1600, 1600, 100, 100);
            using (var g = SD.Graphics.FromImage(doc.Active.Bmp))
                g.FillRectangle(SD.Brushes.Red, rect);
            doc.Touch(rect);
            doc.Commit("Red", brushRegionsTracked: true);
            view.RefreshFromDocument();
            using (var frame = Capture(window)) Assert.Equal(SKColors.Red, frame.GetPixel(200, 200));
            Assert.Same(cached, Cache());
            Assert.Equal(initial, ReadRows(cached, 825, 825));
            view.ZoomAt(anchor, .1);
            using (var frame = Capture(window)) Assert.Equal(SKColors.Red, frame.GetPixel(200, 200));
            Assert.Same(cached, Cache());
            Assert.Equal(new SD.PointF(1650, 1650), view.ToImageUnclamped(anchor));

            view.ZoomAt(anchor, 5);
            doc.Undo();
            view.Refresh();
            using (Capture(window)) { }
            view.ZoomAt(anchor, .2);
            using (var frame = Capture(window)) Assert.Equal(SKColors.White, frame.GetPixel(200, 200));
            view.RefreshCursor();
            using (var frame = Capture(window)) Assert.Equal(SKColors.White, frame.GetPixel(200, 200));
            Assert.Equal(initial, ReadRows(cached, 825, 825));
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CopyPreservesUnpremultipliedBgraIncludingHiddenRgbAndEveryRow()
    {
        const int width = 5, height = 3;
        // Distinct bytes in every channel, including nonzero RGB at alpha zero.
        int[] sourcePixels =
        {
            0x00123456, 0x0100cfff, 0x7f3ca4c7, unchecked((int)0xff123456), 0x005684ff,
            0x157f3400, 0x00641199, unchecked((int)0xbbcc1234), 0x00135724, 0x4fda7b10,
            0x0000ff01, 0x240001ff, 0x3212097d, unchecked((int)0xdb00ffff), 0x0079a30b,
        };
        using var source = Px.Make(width, height);
        Px.Set(source, sourcePixels);
        using var target = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);

        DocumentView.CopyToSurface(target, source);
        Assert.Equal(sourcePixels, ReadRows(target, width, height));
        Assert.Equal(sourcePixels, Px.Get(source));

        // The existing surface is reused for a new frame of the same size.
        Array.Reverse(sourcePixels);
        Px.Set(source, sourcePixels);
        DocumentView.CopyToSurface(target, source);
        Assert.Equal(sourcePixels, ReadRows(target, width, height));
    }

    [AvaloniaFact]
    public void PartialCopyPreservesNeighborsAndHiddenRgbAcrossRows()
    {
        const int width = 5, height = 4;
        const int unchanged = unchecked((int)0xff554433);
        using var source = Px.Make(width, height);
        using var target = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        int[] expected = Enumerable.Repeat(unchanged, width * height).ToArray();
        Px.Set(source, expected);
        DocumentView.CopyToSurface(target, source);

        int[] replacement = Enumerable.Range(0, width * height).Select(index => 0x00123450 + index).ToArray();
        Px.Set(source, replacement);
        var area = new SD.Rectangle(2, 1, 2, 3);
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                expected[y * width + x] = replacement[y * width + x];

        DocumentView.CopyToSurface(target, source, area);
        Assert.Equal(expected, ReadRows(target, width, height));
    }

    [AvaloniaFact]
    public void CanvasPresentsBothLocalEditsEvenWhenNavigatorReadsCompositeBetweenThem()
    {
        using var document = new Document(32, 32, white: true);
        document.AddLayer();
        var view = new DocumentView { Document = document };
        RenderOptions.SetBitmapInterpolationMode(view, BitmapInterpolationMode.None);
        var window = new Window { Width = 220, Height = 220, Content = view };
        window.Show();
        try
        {
            view.RestoreViewport((4, 16, 16));
            using (window.CaptureRenderedFrame()) { }

            document.Active.Bmp.SetPixel(4, 7, SD.Color.Red);
            document.Touch(new SD.Rectangle(4, 7, 1, 1));
            Assert.Equal(SD.Color.Red.ToArgb(), document.Composite().GetPixel(4, 7).ToArgb());
            document.Active.Bmp.SetPixel(19, 13, SD.Color.Blue);
            document.Touch(new SD.Rectangle(19, 13, 1, 1));
            view.RefreshFromDocument();
            using (var frame = Capture(window))
            {
                Assert.Equal(SKColors.Red, frame.GetPixel(34, 46));
                Assert.Equal(SKColors.Blue, frame.GetPixel(94, 70));
                Assert.Equal(SKColors.White, frame.GetPixel(94, 66));
            }

            // A stack-wide visibility change followed by another local edit needs a full copy.
            document.Active.Visible = false;
            document.InvalidateComposite();
            document.Touch(new SD.Rectangle(19, 13, 1, 1));
            view.RefreshFromDocument();
            using (var frame = Capture(window))
            {
                Assert.Equal(SKColors.White, frame.GetPixel(34, 46));
                Assert.Equal(SKColors.White, frame.GetPixel(94, 70));
            }
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void LargeCanvasUsesAVisibleCropThatRefreshesAcrossEditsAndPanning()
    {
        using var document = new Document(9000, 256, white: true);
        document.Active.Bmp.SetPixel(4080, 52, SD.Color.Red);
        document.Active.Bmp.SetPixel(7080, 52, SD.Color.Blue);
        var view = new DocumentView { Document = document };
        RenderOptions.SetBitmapInterpolationMode(view, BitmapInterpolationMode.None);
        var window = new Window { Width = 220, Height = 200, Content = view };
        window.Show();
        try
        {
            view.RestoreViewport((1, -4000, -12));
            using (var first = Capture(window))
                Assert.Equal(SKColors.Red, first.GetPixel(80, 40));
            var surfaceField = typeof(DocumentView).GetField("surface",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var surface = Assert.IsType<WriteableBitmap>(surfaceField!.GetValue(view));
            Assert.InRange(surface.PixelSize.Width, 220, 500);

            document.Active.Bmp.SetPixel(4080, 52, SD.Color.Green);
            document.Touch(new SD.Rectangle(4080, 52, 1, 1));
            document.Active.Bmp.SetPixel(7081, 52, SD.Color.Blue);
            document.Touch(new SD.Rectangle(7081, 52, 1, 1));
            view.RefreshFromDocument();
            using (var edited = Capture(window))
                Assert.Equal(SKColors.Green, edited.GetPixel(80, 40));
            Assert.Same(surface, surfaceField.GetValue(view));

            view.RestoreViewport((1, -7000, -12));
            using (var panned = Capture(window))
            {
                Assert.Equal(SKColors.Blue, panned.GetPixel(80, 40));
                Assert.Equal(SKColors.Blue, panned.GetPixel(81, 40));
                Assert.Equal(SKColors.White, panned.GetPixel(82, 40));
            }
            Assert.NotSame(surface, surfaceField.GetValue(view));
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [Fact]
    public void SampledThumbnailKeepsOpaqueColorsAndDoesNotBlendHiddenRgbIntoAlpha()
    {
        using var source = Px.Make(8, 4);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 8; x++)
                source.SetPixel(x, y, x < 4 ? SD.Color.Blue :
                    y < 2 ? SD.Color.Red : SD.Color.FromArgb(0, 0, 255, 0));

        using var thumbnail = MainWindow.SampleLargeThumbnail(source, 2, 1);
        Assert.Equal(SD.Color.Blue.ToArgb(), thumbnail.GetPixel(0, 0).ToArgb());
        Assert.Equal(SD.Color.FromArgb(128, 255, 0, 0).ToArgb(), thumbnail.GetPixel(1, 0).ToArgb());
    }

    private static SKBitmap Capture(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        using var encoded = new MemoryStream();
        frame.Save(encoded, PngBitmapEncoderOptions.Default);
        encoded.Position = 0;
        return SKBitmap.Decode(encoded);
    }

    private static int[] ReadRows(WriteableBitmap target, int width, int height)
    {
        using var frame = target.Lock();
        var pixels = new int[width * height];
        for (int y = 0; y < height; y++)
            Marshal.Copy(IntPtr.Add(frame.Address, y * frame.RowBytes), pixels, y * width, width);
        return pixels;
    }
}
