// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AutomationWorkflowParityTests
{
    [AvaloniaFact]
    public void GetEditorReportsDefaultsAndSetEditorAppliesToolBrushAndColors()
    {
        using var session = new Session();
        var window = session.Window;

        var initial = Run(window, "get_editor", new { });
        Assert.Equal("Paintbrush", initial.GetProperty("tool").GetString());
        Assert.Contains("Line", initial.GetProperty("tools").EnumerateArray().Select(tool => tool.GetString()));
        Assert.Equal("Round", initial.GetProperty("brush").GetString());
        Assert.Equal(4.0, initial.GetProperty("brushSize").GetDouble());
        Assert.Equal(75, initial.GetProperty("hardness").GetInt32());
        Assert.Equal("#FF000000", initial.GetProperty("primary").GetString());
        Assert.Equal("#FFFFFFFF", initial.GetProperty("secondary").GetString());

        var changed = Run(window, "set_editor", new
        {
            tool = "Line", brushSize = 12.5, hardness = 40,
            primary = "#FF112233", secondary = "#8000FF00",
        });
        Assert.Equal("Line", changed.GetProperty("tool").GetString());
        Assert.Equal(12.5, changed.GetProperty("brushSize").GetDouble());
        Assert.Equal(40, changed.GetProperty("hardness").GetInt32());
        Assert.Equal("#FF112233", changed.GetProperty("primary").GetString());
        Assert.Equal("#8000FF00", changed.GetProperty("secondary").GetString());
        Assert.Equal("Line", window.FindControl<TextBlock>("CurrentTool")!.Text);

        Assert.Throws<ArgumentException>(() =>
            window.TryExecuteAutomationWorkflow("set_editor",
                JsonSerializer.SerializeToElement(new { tool = "No Such Tool" }), out _));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            window.TryExecuteAutomationWorkflow("set_editor",
                JsonSerializer.SerializeToElement(new { brushSize = 900 }), out _));
    }

    [AvaloniaFact]
    public void EditSelectionSelectsAllInvertsAndFillsOrErasesWithinTheMask()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        int history = document.HI;

        var all = Run(window, "edit_selection", new { action = "all" });
        Assert.True(all.GetProperty("hasSelection").GetBoolean());
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Select All", document.Hist[document.HI].Name);

        var inverted = Run(window, "edit_selection", new { action = "invert" });
        Assert.False(inverted.GetProperty("hasSelection").GetBoolean());
        Assert.Equal("Invert Selection", document.Hist[document.HI].Name);

        SetMask(document, 0, 0, 100, 100);
        document.Commit("Fixture");
        document.MarkSaved();
        history = document.HI;

        var filled = Run(window, "edit_selection", new { action = "fill", color = "#FFFF0000" });
        Assert.True(filled.GetProperty("changed").GetBoolean());
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Fill Selection", document.Hist[document.HI].Name);
        Assert.Equal(unchecked((int)0xFFFF0000), document.Active.Bmp.GetPixel(50, 50).ToArgb());
        Assert.Equal(unchecked((int)0xFFFFFFFF), document.Active.Bmp.GetPixel(200, 50).ToArgb());
        document.Undo();
        Assert.Equal(unchecked((int)0xFFFFFFFF), document.Active.Bmp.GetPixel(50, 50).ToArgb());

        SetMask(document, 0, 0, 100, 100);
        document.Commit("Fixture");
        document.MarkSaved();
        var erased = Run(window, "edit_selection", new { action = "erase" });
        Assert.Equal(0, (int)document.Active.Bmp.GetPixel(50, 50).A);
        Assert.Equal(255, (int)document.Active.Bmp.GetPixel(200, 50).A);

        Assert.Throws<ArgumentException>(() =>
            window.TryExecuteAutomationWorkflow("edit_selection",
                JsonSerializer.SerializeToElement(new { action = "bogus" }), out _));
    }

    [AvaloniaFact]
    public void EditImageFlipsResizesRotatesAndUndoes()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        document.Active.Bmp.SetPixel(0, 0, SD.Color.Red);
        document.Touch();
        document.Commit("Fixture");
        document.MarkSaved();
        int history = document.HI;

        var flip = Run(window, "edit_image", new { action = "flip_horizontal" });
        Assert.Equal(document.W, flip.GetProperty("width").GetInt32());
        Assert.Equal("Flip Horizontal", document.Hist[document.HI].Name);
        Assert.Equal(unchecked((int)0xFFFF0000), document.Active.Bmp.GetPixel(document.W - 1, 0).ToArgb());
        document.Undo();
        Assert.Equal(unchecked((int)0xFFFF0000), document.Active.Bmp.GetPixel(0, 0).ToArgb());

        var resized = Run(window, "edit_image", new { action = "resize", width = 400, height = 300 });
        Assert.Equal(400, resized.GetProperty("width").GetInt32());
        Assert.Equal(300, resized.GetProperty("height").GetInt32());
        Assert.Equal("Resize Image", document.Hist[document.HI].Name);
        document.Undo();
        Assert.Equal(800, document.W);
        Assert.Equal(600, document.H);

        var rotated = Run(window, "edit_image", new { action = "rotate", degrees = 90 });
        Assert.Equal(600, rotated.GetProperty("width").GetInt32());
        Assert.Equal(800, rotated.GetProperty("height").GetInt32());
        Assert.StartsWith("Rotate", document.Hist[document.HI].Name);

        Assert.Throws<ArgumentException>(() =>
            window.TryExecuteAutomationWorkflow("edit_image",
                JsonSerializer.SerializeToElement(new { action = "rotate", degrees = 135 }), out _));
        Assert.Throws<ArgumentException>(() =>
            window.TryExecuteAutomationWorkflow("edit_image",
                JsonSerializer.SerializeToElement(new { action = "bogus" }), out _));
    }

    [AvaloniaFact]
    public void EditLayersDuplicatesMovesFlipsMergesAndDeletes()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;

        var duplicate = Run(window, "edit_layers", new { action = "duplicate" });
        Assert.Equal(2, duplicate.GetProperty("layers").GetInt32());
        Assert.Equal(1, duplicate.GetProperty("activeLayer").GetInt32());
        Assert.Equal("Duplicate Layer", document.Hist[document.HI].Name);
        Assert.EndsWith("copy", document.Active.Name);

        var moved = Run(window, "edit_layers", new { action = "move_down" });
        Assert.Equal(0, moved.GetProperty("activeLayer").GetInt32());
        Assert.Equal("Move Layer Down", document.Hist[document.HI].Name);

        Run(window, "edit_layers", new { action = "move_up" });
        Assert.Equal(1, document.Cur);
        Run(window, "edit_layers", new { action = "flip_horizontal" });
        Assert.Equal("Flip Layer Horizontal", document.Hist[document.HI].Name);

        var merged = Run(window, "edit_layers", new { action = "merge_down" });
        Assert.Equal(1, merged.GetProperty("layers").GetInt32());
        Assert.Equal("Merge Layer Down", document.Hist[document.HI].Name);

        Run(window, "edit_layers", new { action = "duplicate" });
        var deleted = Run(window, "edit_layers", new { action = "delete" });
        Assert.Equal(1, deleted.GetProperty("layers").GetInt32());
        Assert.Equal("Delete Layer", document.Hist[document.HI].Name);

        Assert.Throws<ArgumentException>(() =>
            window.TryExecuteAutomationWorkflow("edit_layers",
                JsonSerializer.SerializeToElement(new { action = "bogus" }), out _));
    }

    [AvaloniaFact]
    public void TimelapseRecordsPausesReportsStatusAndExportsGif()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-timelapse-" + Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            var status = Run(window, "timelapse", new { action = "status" });
            Assert.True(status.GetProperty("recording").GetBoolean());
            int statusFrames = status.GetProperty("frames").GetInt32();
            Assert.True(statusFrames >= 1);

            var paused = Run(window, "timelapse", new { action = "pause" });
            Assert.False(paused.GetProperty("recording").GetBoolean());

            // An unchanged composite is deliberately deduplicated on resume.
            var recorded = Run(window, "timelapse", new { action = "record" });
            Assert.True(recorded.GetProperty("recording").GetBoolean());
            Assert.Equal(statusFrames, recorded.GetProperty("frames").GetInt32());

            window.ExecuteAutomation("paint_stroke", JsonSerializer.SerializeToElement(new
            {
                points = new[] { new { x = 15, y = 15 } }, size = 12, color = "#CC0000",
            }));
            Assert.Equal(statusFrames + 1, document.Timelapse.Count);

            var exported = Run(window, "timelapse", new
            {
                action = "export", path, fps = 8, includeSummary = false, overwrite = false,
            });
            Assert.Equal(path, exported.GetProperty("path").GetString());
            Assert.Equal(document.Timelapse.Count, exported.GetProperty("frames").GetInt32());
            Assert.True(File.Exists(path));

            Assert.Throws<ArgumentException>(() =>
                window.TryExecuteAutomationWorkflow("timelapse",
                    JsonSerializer.SerializeToElement(new { action = "bogus" }), out _));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void ResizeSelectionExpandsAndContractsTheMaskAndRequiresASelection()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;

        Assert.Throws<InvalidOperationException>(() =>
            window.TryExecuteAutomationWorkflow("resize_selection",
                JsonSerializer.SerializeToElement(new { radius = 2 }), out _));

        document.Mask = new byte[document.W * document.H];
        document.Mask[300 * document.W + 400] = 255;
        document.Commit("Fixture");
        document.MarkSaved();
        int history = document.HI;

        var expanded = Run(window, "resize_selection", new { radius = 3, expand = true });
        Assert.True(expanded.GetProperty("selected").GetBoolean());
        Assert.Equal("Expand Selection", document.Hist[document.HI].Name);
        Assert.Equal(history + 1, document.HI);
        Assert.NotEqual(0, (int)document.Mask[300 * document.W + 402]);
        Assert.NotEqual(0, (int)document.Mask[300 * document.W + 398]);

        SetMask(document, 100, 100, 100, 100);
        document.Commit("Fixture");
        document.MarkSaved();
        var contracted = Run(window, "resize_selection", new { radius = 5, expand = false });
        Assert.True(contracted.GetProperty("selected").GetBoolean());
        Assert.Equal("Contract Selection", document.Hist[document.HI].Name);
        Assert.Equal(0, (int)document.Mask[100 * document.W + 100]);
        Assert.NotEqual(0, (int)document.Mask[150 * document.W + 150]);
    }

    [AvaloniaFact]
    public void DrawShapeStagesDraftWithoutCommittingAndReportsBounds()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        int history = document.HI;

        var staged = Run(window, "draw_shape", new
        {
            shape = "Rectangle", x = 10, y = 10, width = 40, height = 30, finish = false,
        });
        Assert.True(staged.GetProperty("pending").GetBoolean());
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);

        var state = JsonDocument.Parse(JsonSerializer.Serialize(
            window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })))).RootElement;
        var pending = state.GetProperty("pendingEdit");
        Assert.Equal("Rectangle", pending.GetProperty("name").GetString());
        Assert.Equal(10f, pending.GetProperty("x").GetSingle());
        Assert.Equal(10f, pending.GetProperty("y").GetSingle());
        Assert.Equal(40f, pending.GetProperty("width").GetSingle());
        Assert.Equal(30f, pending.GetProperty("height").GetSingle());

        // Switching tools flushes the pending draft through the real editor lifecycle.
        Run(window, "set_editor", new { tool = "Paintbrush" });
    }

    [AvaloniaFact]
    public void DrawShapeCommitsGeometricPresetsAndLineAsOneUndoableEntry()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;

        var rectangle = Run(window, "draw_shape", new
        {
            shape = "Rectangle", x = 10, y = 10, width = 40, height = 30,
            strokeWidth = 1, fill = 0, color = "#FF000000",
        });
        Assert.False(rectangle.GetProperty("pending").GetBoolean());
        Assert.Equal("Rectangle", document.Hist[document.HI].Name);
        Assert.Equal(SD.Color.White.ToArgb(), document.Active.Bmp.GetPixel(30, 25).ToArgb());
        Assert.Contains(Pixels(document), argb => (argb >>> 24) != 0 &&
            ((argb >> 16) & 0xFF) < 120 && ((argb >> 8) & 0xFF) < 120 && (argb & 0xFF) < 120);
        document.Undo();
        Assert.All(Pixels(document), argb => Assert.Equal(unchecked((int)0xFFFFFFFF), argb));

        var star = Run(window, "draw_shape", new
        {
            shape = "Star", x = 50, y = 50, width = 80, height = 80,
            strokeWidth = 1, fill = 1, color = "#FFFF0000",
        });
        Assert.Equal("Star", document.Hist[document.HI].Name);
        var center = document.Active.Bmp.GetPixel(90, 90);
        Assert.True(center.R > 200 && center.G < 60 && center.B < 60);
        document.Undo();

        var line = Run(window, "draw_shape", new
        {
            shape = "Line", x = 20, y = 100, width = 100, height = 60,
            strokeWidth = 3, color = "#FF000000",
        });
        Assert.Equal("Line", document.Hist[document.HI].Name);
        bool stroke = false;
        for (int y = 120; y <= 140 && !stroke; y++)
            for (int x = 60; x <= 80; x++)
            {
                var pixel = document.Active.Bmp.GetPixel(x, y);
                if (pixel.R < 80 && pixel.G < 80 && pixel.B < 80) { stroke = true; break; }
            }
        Assert.True(stroke);
        document.Undo();

        var editable = Run(window, "draw_shape", new
        {
            shape = "Triangle", x = 60, y = 60, width = 100, height = 100,
            strokeWidth = 2, fill = 0, color = "#FF0000FF", editableLayer = true,
        });
        Assert.Equal(2, document.Layers.Count);
        Assert.Equal("Triangle", document.Hist[document.HI].Name);
        Assert.NotNull(document.Active.Settings.Shape);

        Assert.Throws<ArgumentException>(() =>
            window.TryExecuteAutomationWorkflow("draw_shape",
                JsonSerializer.SerializeToElement(new { shape = "Freeform Shape", x = 0, y = 0, width = 10, height = 10 }), out _));
        Assert.Throws<ArgumentException>(() =>
            window.TryExecuteAutomationWorkflow("draw_shape",
                JsonSerializer.SerializeToElement(new { shape = "Nope", x = 0, y = 0, width = 10, height = 10 }), out _));
    }

    private static JsonElement Run(MainWindow window, string command, object args)
    {
        var element = JsonSerializer.SerializeToElement(args);
        Assert.True(window.TryExecuteAutomationWorkflow(command, element, out var result));
        return JsonDocument.Parse(JsonSerializer.Serialize(result)).RootElement.Clone();
    }

    private static int[] Pixels(Document document) => Px.Get(document.Active.Bmp);

    private static void SetMask(Document document, int x, int y, int width, int height)
    {
        document.Mask = new byte[document.W * document.H];
        for (int row = y; row < y + height; row++)
            Array.Fill(document.Mask, (byte)255, row * document.W + x, width);
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new();
        internal DocumentView View { get; }
        internal Document Document => View.Document;

        internal Session()
        {
            Window.Show();
            View = Window.FindControl<DocumentView>("View")!;
        }

        public void Dispose()
        {
            Document.MarkSaved();
            Window.Close();
        }
    }
}
