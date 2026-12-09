// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class BrushCurveSvgTests
{
    [Fact]
    public void ResponseKnotsInterpolateAndNormalize()
    {
        var curve = new BrushResponseCurve(-1, .2f, .5f, 1, 8);
        var safe = curve.Normalize(2);
        Assert.Equal(0, safe.Evaluate(0));
        Assert.Equal(.1f, safe.Evaluate(.125f), 3);
        Assert.Equal(.75f, safe.Evaluate(.625f), 3);
        Assert.Equal(2, safe.Evaluate(1));
        Assert.Null(new BrushInputCurves().Normalize());
    }

    [Fact]
    public void PressureAndSpeedCurvesAffectRasterAndPressureCurvesDontAffectMouse()
    {
        var preset = new BrushPreset("Curve test", DefaultHardness: 100, Advanced: new BrushAdvancedSettings(InputCurves:
            new BrushInputCurves(PressureOpacity: new(0, .25f, .5f, .75f, 1), SpeedOpacity: new(1, .8f, .6f, .4f, .2f))));
        int PixelAlpha(bool pen, float pressure, float speed)
        {
            using var bitmap = Px.Make(32, 32);
            var raster = new BrushPresetRaster(bitmap, 32, 32, preset, SD.Color.Red, SD.Color.Black,
                10, 100, 1, false, usePresetPressure: pen);
            raster.Add(new SD.PointF(16.5f, 16.5f), pressure, speed);
            return bitmap.GetPixel(16, 16).A;
        }
        Assert.Equal(0, PixelAlpha(true, 0, 0));
        Assert.InRange(PixelAlpha(true, .5f, .5f), 75, 78);
        Assert.InRange(PixelAlpha(true, 1, 1), 50, 52);
        Assert.Equal(255, PixelAlpha(false, 0, 0));
    }

    [Fact]
    public void SvgPathRetainsEvenOddGeometryAndScalesAsVector()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="10 20 20 10">
                <path fill="#f00" fill-rule="evenodd"
                  d="M10 20 H30 V30 H10 Z M17 23 H23 V27 H17 Z" />
            </svg>
            """;
        BrushMaterial material = Read(svg);
        Assert.NotNull(material.VectorTip);
        Assert.Equal(128, material.Width);
        Assert.Equal(64, material.Height);
        var enlarged = SvgBrushTipImport.RenderForStroke(material, 400);
        Assert.Equal(448, enlarged.Width);
        Assert.Equal(224, enlarged.Height);
        Assert.Same(enlarged, SvgBrushTipImport.RenderForStroke(material, 429));
        static (byte R, byte A) Sample(BrushMaterial m, int x, int y)
        {
            int i = (y * m.Width + x) * 4;
            return (m.Rgba[i], m.Rgba[i + 3]);
        }
        Assert.Equal(((byte)255, (byte)255), Sample(enlarged, 20, 20));
        Assert.Equal((byte)0, Sample(enlarged, 200, 100).A);
        Assert.Equal(material.VectorTip, enlarged.VectorTip);
    }

    [Theory]
    [InlineData("<!DOCTYPE svg [<!ENTITY x SYSTEM 'file:///not-allowed'>]><svg viewBox='0 0 4 4'><path d='&x;'/></svg>")]
    [InlineData("<svg viewBox='0 0 4 4'><script>ignored()</script><path d='M0 0H4V4Z'/></svg>")]
    [InlineData("<svg viewBox='0 0 4 4'><path href='https://example.invalid/a' d='M0 0H4V4Z'/></svg>")]
    [InlineData("<svg viewBox='0 0 4 4'><path fill='url(#paint)' d='M0 0H4V4Z'/></svg>")]
    [InlineData("<svg viewBox='0 0 4 4'>not geometry<path d='M0 0H4V4Z'/></svg>")]
    [InlineData("<?xml-stylesheet href='https://example.invalid/external.css'?><svg viewBox='0 0 4 4'><path d='M0 0H4V4Z'/></svg>")]
    [InlineData("<svg viewBox='0 0 4 4'><path d='M0 0H1e30V4Z'/></svg>")]
    public void UnsupportedOrActiveSvgIsRejected(string svg) => Assert.Throws<InvalidDataException>(() => Read(svg));

    [AvaloniaFact]
    public void BrushLabSavesOptionalResponseKnots()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-curves-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(folder) };
        window.Show();
        try
        {
            var edit = window.EditBrushDynamicsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            var tabs = dialog.GetVisualDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 5;
            Realize(dialog);
            var enable = ControlByName<CheckBox>(dialog, "Pressure → size");
            enable.IsChecked = true;
            Realize(dialog);
            ControlByName<NumericUpDown>(dialog, "Pressure → size at 50%").Value = 73;
            dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "OK"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(edit.IsCompletedSuccessfully);
            Assert.Equal(.73f, edit.Result.Advanced.InputCurves.PressureSize.Middle, 4);
            Assert.Equal(edit.Result.Advanced.InputCurves, Assert.Single(new CustomBrushLibrary(folder).Load()).Advanced.InputCurves);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static BrushMaterial Read(string content)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(content));
        return SvgBrushTipImport.Read(input);
    }

    private static T ControlByName<T>(Window doc, string name) where T : Control =>
        doc.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }
}
