// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionFileRoutingTests
{
    [AvaloniaFact]
    public async Task MainOpenRoutesPrecisePngAndProjectWithoutReplacingOtherDocuments()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gmpdt-precision-open-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var main = new MainWindow();
        main.Show();
        try
        {
            var source = HighDepthPng.Blank(4, 4);
            var stroke = new HighDepthPng.PaintStroke(source, (0x1235, 0xABCD, 0x6789), 65535, 1, erase: false);
            stroke.DrawSegment(1.5, 2.5, 1.5, 2.5);
            string png = Path.Combine(dir, "depth.PNG");
            stroke.Image.SaveNewFile(png);
            string layered = Path.Combine(dir, "depth.gmp16");
            using (var file = File.Create(layered)) new HighDepthProject(stroke.Image, "Precise").Write(file);

            Assert.True(await main.TryOpenPrecisionPathAsync(png));
            var pngWindow = Assert.IsType<HighDepthPngWindow>(Assert.Single(main.OwnedWindows));
            pngWindow.InspectPixel(1, 2);
            Assert.Equal("(1, 2)    R 4661    G 43981    B 26505    A 65535", pngWindow.InspectedValues);

            Assert.True(await main.TryOpenPrecisionPathAsync(layered));
            Assert.Equal(2, main.OwnedWindows.Count());
            var layerWindow = Assert.IsType<HighDepthPngWindow>(main.OwnedWindows.Single(window => window != pngWindow));
            layerWindow.InspectPixel(1, 2);
            Assert.Equal(pngWindow.InspectedValues, layerWindow.InspectedValues);

            string low = Path.Combine(dir, "normal.png");
            using var normal = new System.Drawing.Bitmap(4, 4);
            normal.Save(low, System.Drawing.Imaging.ImageFormat.Png);
            Assert.False(await main.TryOpenPrecisionPathAsync(low));
            Assert.Equal(2, main.OwnedWindows.Count());
            Assert.False(await main.TryOpenPrecisionPathAsync(Path.Combine(dir, "ordinary.jpg")));
        }
        finally
        {
            foreach (var window in main.OwnedWindows.ToArray()) window.Close();
            main.Close();
            Directory.Delete(dir, recursive: true);
        }
    }
}
