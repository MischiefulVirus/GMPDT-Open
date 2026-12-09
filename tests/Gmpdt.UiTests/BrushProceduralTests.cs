// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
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

public sealed class BrushProceduralTests
{
    [Fact]
    public void FormulasAreScopedDeterministicAndClamped()
    {
        const string script = """
            # Rotation varies by brush diameter.
            size = 1 + 2 * pressure
            opacity = clamp(1 - speed) * .5
            spacing = 2 - 1 - .5
            angle = (floor(distance) % 4) * 90
            hue = 120 * noise(floor(distance))
            """;
        Assert.True(BrushProceduralProgram.TryCompile(script, out var program, out var error), error);
        var output = program.Evaluate(.75f, .2f, 2.2f, 414);
        Assert.Equal(2, output.Size);
        Assert.Equal(.4f, output.Opacity, 4);
        Assert.Equal(.5f, output.Spacing, 4);
        Assert.Equal(180, output.Angle);
        Assert.Equal(output, program.Evaluate(.75f, .2f, 2.2f, 414));
        Assert.NotEqual(output.Hue, program.Evaluate(.75f, .2f, 2.2f, 17).Hue);
        Assert.True(BrushProceduralProgram.TryCompile("opacity=1/0\nsize=pow(-1, .5)\nhue=10000", out program, out error), error);
        output = program.Evaluate(float.NaN, float.NaN, float.NaN, 0);
        Assert.Equal(.05f, output.Size);
        Assert.Equal(0, output.Opacity);
        Assert.Equal(180, output.Hue);
    }

    [Theory]
    [InlineData("size = Process.Start(1)")]
    [InlineData("opacity = pressure; spacing = 0")]
    [InlineData("size = 1\nsize = 2")]
    [InlineData("spacing = 1e900")]
    [InlineData("color = 1")]
    [InlineData("angle = (((((((((((((((((((((((((((1)))))))))))))))))))))))))))")]
    [InlineData("hue = while(1)")]
    [InlineData("opacity = mix(0, 1)")]
    [InlineData("opacity = sin(0, 1)")]
    public void InvalidOrActiveTextCannotBecomeAPreset(string script)
    {
        Assert.False(BrushProceduralProgram.TryCompile(script, out var program, out var error));
        Assert.Null(program);
        Assert.StartsWith("Line ", error);
        var preset = new BrushPreset("Invalid") { ProceduralScript = script };
        Assert.False(CustomBrushLibrary.TryValidate(preset, out _, out _));
        using var bitmap = Px.Make(32, 32);
        var raster = new BrushPresetRaster(bitmap, 32, 32, preset, SD.Color.Red, SD.Color.Blue, 10, 100, 1, false);
        raster.Add(new SD.PointF(12.5f, 12.5f));
        Assert.Equal(SD.Color.Red.ToArgb(), bitmap.GetPixel(12, 12).ToArgb());
    }

    [Fact]
    public void EnforcesSourceAndOperationBudgets()
    {
        Assert.False(BrushProceduralProgram.TryCompile("size=1#" + new string('a', 3000), out _, out _));
        Assert.False(BrushProceduralProgram.TryCompile("size=" + string.Join("+", Enumerable.Repeat("1", 40)), out _, out _));
        Assert.True(BrushProceduralProgram.TryCompile("# no formulas\n", out var result, out var error), error);
        Assert.Null(result);
    }

    [Fact]
    public void RasterAppliesFormulasToSpacingOpacityAndPigment()
    {
        var preset = new BrushPreset("Green beads", DefaultSpacing: 100)
        {
            ProceduralScript = "size = 0.5\nspacing = 2\nopacity = pressure * (1 - speed)\nhue = 120",
        };
        using var bitmap = Px.Make(72, 28);
        var raster = new BrushPresetRaster(bitmap, 72, 28, preset, SD.Color.Red, SD.Color.Blue, 12, 100, 1, false);
        Assert.True(raster.UsesSpeed);
        raster.Add(new SD.PointF(12.5f, 12.5f), .5f, 0);
        raster.Add(new SD.PointF(60.5f, 12.5f), 1, .5f);
        raster.Finish();
        Assert.InRange(bitmap.GetPixel(12, 12).A, 127, 128);
        Assert.InRange(bitmap.GetPixel(60, 12).A, 127, 128);
        Assert.True(bitmap.GetPixel(12, 12).G > 250);
        Assert.Equal(0, bitmap.GetPixel(12, 12).R);
        Assert.Equal(0, bitmap.GetPixel(18, 12).A);
        Assert.True(bitmap.GetPixel(24, 12).A > 0);
    }

    [AvaloniaFact]
    public void AuthoringInBrushLabPreviewsValidScriptAndSavesIt()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-formulas-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(folder) };
        window.Show();
        try
        {
            var pending = window.EditBrushDynamicsAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            Click(dialog, "Edit brush script…");
            Realize(dialog);

            var source = dialog.GetVisualDescendants().OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "Brush formula source");
            var sample = dialog.GetVisualDescendants().OfType<BrushLabSurface>().First();
            var pixels = sample.ReadPixels();
            Assert.Contains(pixels, pixel => (pixel >>> 24) > 0);

            source.Text = "opacity = readfile(1)";
            Realize(dialog);
            Assert.False(FindButton(dialog, "OK").IsEnabled);

            source.Text = "opacity = 0";
            Realize(dialog);
            Assert.True(FindButton(dialog, "OK").IsEnabled);
            Assert.All(sample.ReadPixels(), pixel => Assert.Equal(0, pixel >>> 24));
            Click(dialog, "OK");
            Dispatcher.UIThread.RunJobs();
            Assert.True(pending.IsCompletedSuccessfully);
            Assert.Equal(source.Text, pending.Result.ProceduralScript);
            Assert.Equal(source.Text, Assert.Single(new CustomBrushLibrary(folder).Load()).ProceduralScript);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static Button FindButton(Window dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));

    private static void Click(Window dialog, string label) =>
        FindButton(dialog, label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }
}
