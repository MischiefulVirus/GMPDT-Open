// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

/// <summary>
/// Drives the named <see cref="MainWindow.TryExecuteAutomationLayerStudio"/> handler against a
/// disposable headless <see cref="MainWindow"/>, using the same serialized anonymous payloads the
/// MCP bridge would send. Each case asserts either the committed document/undo state or the
/// explicit draft-rejection and input-validation paths from the WinForms StudioAutomation handlers.
/// </summary>
public sealed class AutomationLayerStudioParityTests : IDisposable
{
    private readonly string root;

    public AutomationLayerStudioParityTests()
    {
        root = Path.Combine(Path.GetTempPath(), "gmpdt-studio-layers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private string TempFile(string name) => Path.Combine(root, name);

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Pump();
        }

        public Document Document => Window.FindControl<DocumentView>("View")!.Document;

        public void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            // Drop any still-open draft before the tabs are discarded so a text/warp/placement
            // draft never outlives the document it points at.
            Invoke(Window, "CancelCanvasDraft");
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible)
            {
                int count = State(Window).GetProperty("tabs").GetArrayLength();
                for (int index = count - 1; index >= 0; index--)
                    Run(Window, "close_tab", new { index, discard = true });
            }
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static object Run(MainWindow window, string command, object args = null) =>
        window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { }));

    private static JsonElement State(MainWindow window) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })));

    private static (bool ok, object result) Try(MainWindow window, string command, object args = null) =>
        (window.TryExecuteAutomationLayerStudio(command, JsonSerializer.SerializeToElement(args ?? new { }),
            out var result), result);

    private static JsonElement Payload(object result) => JsonSerializer.SerializeToElement(result);

    private static void Invoke(MainWindow window, string name) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);

    private static readonly object[] MeshNine =
    {
        new { x = 0d, y = 0d }, new { x = 12d, y = 0d }, new { x = 24d, y = 0d },
        new { x = 0d, y = 12d }, new { x = 12d, y = 12d }, new { x = 24d, y = 12d },
        new { x = 0d, y = 24d }, new { x = 12d, y = 24d }, new { x = 24d, y = 24d },
    };

    [AvaloniaFact]
    public void AdjustmentAndLayerEffectFollowTheOriginalGuardsAndHistory()
    {
        using var session = new Session();
        var window = session.Window;
        Run(window, "new_image", new { width = 32, height = 32, name = "Studio" });
        var doc = session.Document;
        int baseline = doc.HI;

        // No existing adjustment to edit on a plain raster layer.
        Assert.Throws<InvalidOperationException>(() =>
            Try(window, "set_adjustment", new { effect = "Color Balance", create = false }));

        var created = Try(window, "set_adjustment", new { effect = "Color Balance" });
        Assert.True(created.ok);
        Assert.Equal(1, Payload(created.result).GetProperty("index").GetInt32());
        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal(1, doc.Cur);
        Assert.NotNull(doc.Active.Settings.Adjustment);
        Assert.Equal("Color Balance", doc.Active.Settings.Adjustment.Effect);
        Assert.Equal("Add Adjustment Layer", doc.Hist[doc.HI].Name);
        Assert.Equal(baseline + 1, doc.HI);

        // Adjustment layers reject editable effects; the raster path accepts them.
        Assert.Throws<InvalidOperationException>(() =>
            Try(window, "set_layer_effect", new { effect = "Outer Glow" }));

        Run(window, "history", new { action = "undo" });
        Assert.Single(doc.Layers);
        Assert.Null(doc.Active.Settings.Adjustment);
        Assert.Equal(baseline, doc.HI);

        var set = Try(window, "set_layer_effect", new { effect = "Outer Glow" });
        Assert.True(set.ok);
        Assert.Equal("Outer Glow", doc.Active.Settings.LayerEffect!.Effect);
        Assert.Equal("Outer Glow", Payload(set.result).GetProperty("effect").GetString());
        Assert.Equal("Editable Layer Effect", doc.Hist[doc.HI].Name);

        var removed = Try(window, "set_layer_effect", new { remove = true });
        Assert.True(removed.ok);
        Assert.Null(doc.Active.Settings.LayerEffect);

        Assert.Throws<ArgumentException>(() =>
            Try(window, "set_adjustment", new { effect = "Not A Real Effect" }));
        Assert.Throws<ArgumentException>(() =>
            Try(window, "set_adjustment", new { effect = "Color Balance", values = new double[] { 1 } }));
        Assert.Throws<ArgumentException>(() =>
            Try(window, "set_layer_effect", new { effect = "Outer Glow", parameters = new { bogus = 1 } }));

        session.Pump();
    }

    [AvaloniaFact]
    public void EditTextAndVectorLayersReopenExistingMetadataOnly()
    {
        using var session = new Session();
        var window = session.Window;
        Run(window, "new_image", new { width = 32, height = 32, name = "Editable" });
        var doc = session.Document;

        Assert.Throws<InvalidOperationException>(() => Try(window, "edit_text_layer"));
        Assert.Throws<InvalidOperationException>(() => Try(window, "edit_vector_layer"));

        var text = new TextLayerData("Hi", 2, 2, "Arial", 12, 0, 0,
            unchecked((int)0xFF000000), true, 0, unchecked((int)0xFF000000), 0, 0, false);
        doc.Active.Settings = doc.Active.Settings with { Text = text };
        var textEdit = Try(window, "edit_text_layer");
        Assert.True(textEdit.ok);
        Assert.True(Payload(textEdit.result).GetProperty("pending").GetBoolean());

        // A pending text draft blocks the next studio command, as in WinForms.
        Assert.Throws<InvalidOperationException>(() =>
            Try(window, "set_layer_effect", new { effect = "Outer Glow" }));
        Invoke(window, "CancelCanvasDraft");

        var shape = new ShapeLayerData(1, unchecked((int)0xFFFF0000), unchecked((int)0xFF0000FF), 2, 0, 0,
            true, false, 2, 2, 10, 10,
            new float[] { 2, 2, 12, 2, 2, 12, 12, 12, 2, 2, 10, 10 });
        doc.Active.Settings = doc.Active.Settings with { Shape = shape };
        var vectorEdit = Try(window, "edit_vector_layer");
        Assert.True(vectorEdit.ok);
        Assert.True(Payload(vectorEdit.result).GetProperty("pending").GetBoolean());
        Assert.True(window.HasVectorDraft);

        session.Pump();
    }

    [AvaloniaFact]
    public void WarpStagesWithoutTouchingPixelsThenCommitsOneHistoryEntry()
    {
        using var session = new Session();
        var window = session.Window;
        Run(window, "new_image", new { width = 24, height = 24, name = "Warp" });
        var doc = session.Document;
        var before = Px.Get(doc.Active.Bmp);
        int baseline = doc.HI;

        var staged = Try(window, "warp_layer", new { points = MeshNine });
        Assert.True(staged.ok);
        Assert.True(Payload(staged.result).GetProperty("pending").GetBoolean());
        Assert.True(window.HasWarp);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
        Assert.Equal(baseline, doc.HI);

        // The pending warp blocks exports; it must be finished or cancelled first.
        Assert.Throws<InvalidOperationException>(() =>
            Try(window, "export_layer_png", new { path = TempFile("blocked.png") }));
        Invoke(window, "CancelWarp");
        Assert.False(window.HasWarp);

        var perspective = new[]
        {
            new { x = 0d, y = 0d }, new { x = 24d, y = 0d },
            new { x = 0d, y = 24d }, new { x = 24d, y = 24d },
        };
        var done = Try(window, "warp_layer", new { points = perspective, perspective = true, finish = true });
        Assert.True(done.ok);
        Assert.False(Payload(done.result).GetProperty("pending").GetBoolean());
        Assert.Equal("Perspective Warp", doc.Hist[doc.HI].Name);
        Assert.Equal(baseline + 1, doc.HI);

        Run(window, "history", new { action = "undo" });
        Assert.Equal(baseline, doc.HI);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));

        Assert.Throws<ArgumentException>(() =>
            Try(window, "warp_layer", new { points = new[] { new { x = 0, y = 0 } } }));

        session.Pump();
    }

    [AvaloniaFact]
    public void LayerPngAndCmykExportsAreAtomicAndGuardExtensionsAndOverwrite()
    {
        using var session = new Session();
        var window = session.Window;
        Run(window, "new_image", new { width = 8, height = 8, name = "Export", transparent = true });
        var doc = session.Document;
        Run(window, "paint_stroke", new
        {
            points = new[] { new { x = 2, y = 2 } },
            size = 2,
            antialias = false,
            color = "#FF0000",
        });

        string png = TempFile("layer.png");
        var exported = Try(window, "export_layer_png", new { path = png });
        Assert.True(exported.ok);
        Assert.Equal(png, Payload(exported.result).GetProperty("path").GetString());
        Assert.True(File.Exists(png));
        using (var image = new SD.Bitmap(png))
        {
            Assert.Equal(255, image.GetPixel(2, 2).A);
            Assert.Equal(0, image.GetPixel(6, 6).A);
        }
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));

        Assert.Throws<ArgumentException>(() =>
            Try(window, "export_layer_png", new { path = TempFile("layer.jpg") }));

        string kept = TempFile("keep.png");
        File.WriteAllText(kept, "keep-me");
        Assert.Throws<IOException>(() =>
            Try(window, "export_layer_png", new { path = kept }));
        Assert.Equal("keep-me", File.ReadAllText(kept));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));

        Assert.True(Try(window, "export_layer_png", new { path = kept, overwrite = true }).ok);
        using (var replaced = new SD.Bitmap(kept))
            Assert.Equal(255, replaced.GetPixel(2, 2).A);

        string tiff = TempFile("composite.tif");
        Assert.True(Try(window, "export_cmyk", new { path = tiff }).ok);
        var header = File.ReadAllBytes(tiff);
        Assert.True(header.Length > 8);
        Assert.Equal(new byte[] { 0x49, 0x49, 42, 0 }, header.Take(4).ToArray());
        Assert.Throws<ArgumentException>(() =>
            Try(window, "export_cmyk", new { path = TempFile("composite.png") }));

        // Adjustment layers refuse a raw-layer export.
        Try(window, "set_adjustment", new { effect = "Color Balance" });
        Assert.Throws<InvalidOperationException>(() =>
            Try(window, "export_layer_png", new { path = TempFile("adjustment.png") }));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));

        session.Pump();
    }

    [AvaloniaFact]
    public void PlaceQrUsesTheDraftWorkflowAndValidatesTextAndScale()
    {
        using var session = new Session();
        var window = session.Window;
        Run(window, "new_image", new { width = 64, height = 64, name = "QR", transparent = true });
        var doc = session.Document;
        int layers = doc.Layers.Count;
        int baseline = doc.HI;

        var staged = Try(window, "place_qr", new { text = "hello world", scale = 2, x = 4, y = 4 });
        Assert.True(staged.ok);
        Assert.True(Payload(staged.result).GetProperty("pending").GetBoolean());
        Assert.True(window.HasPlacement);
        Assert.Equal(layers, doc.Layers.Count);
        Assert.Equal(baseline, doc.HI);
        Assert.Throws<InvalidOperationException>(() =>
            Try(window, "set_layer_effect", new { effect = "Outer Glow" }));
        Invoke(window, "CancelPlacement");
        Assert.False(window.HasPlacement);

        var done = Try(window, "place_qr",
            new { text = "hello world", scale = 2, x = 4, y = 4, finish = true });
        Assert.True(done.ok);
        Assert.False(Payload(done.result).GetProperty("pending").GetBoolean());
        Assert.Equal(layers + 1, doc.Layers.Count);
        Assert.Equal("QR Code", doc.Active.Name);
        Assert.Equal("Place QR Code", doc.Hist[doc.HI].Name);
        Assert.Contains(Px.Get(doc.Active.Bmp), pixel => (pixel >>> 24) != 0);

        Run(window, "history", new { action = "undo" });
        Assert.Equal(layers, doc.Layers.Count);

        Assert.Throws<ArgumentException>(() => Try(window, "place_qr", new { text = "" }));
        Assert.Throws<ArgumentException>(() =>
            Try(window, "place_qr", new { text = new string('a', 1001) }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Try(window, "place_qr", new { text = "x", scale = 0 }));

        session.Pump();
    }
}
