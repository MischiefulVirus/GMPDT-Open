// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace Gmpdt.UiTests;

/// <summary>
/// Exercises the safe local draft editor slice routed through
/// MainWindow.TryExecuteAutomationDraft: place_image/set_placement, draw_text/update_text,
/// finish_edit/cancel_edit and transform_selection. The bridge transport and root dispatcher
/// wiring are owned elsewhere; these tests call the routed handler directly.
/// Tested gaps: no draw_shape/draw_gradient draft automation, no edit_text_layer or
/// edit_vector_layer reopen, no warp/QR, and oversized place_image is staged without the
/// interactive size dialog while honoring the explicit expand flag.
/// </summary>
public sealed class AutomationDraftParityTests
{
    private const int Ink = unchecked((int)0xff86d224);

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; }
        internal DocumentView View { get; }
        internal Document Doc => View.Document;

        internal Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View")!;
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        internal object Call(string command, object args) =>
            Window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args));

        internal static JsonElement State(object result) => JsonSerializer.SerializeToElement(result);

        public void Dispose()
        {
            try { Window.ExecuteAutomation("cancel_edit", JsonSerializer.SerializeToElement(new { })); }
            catch { }
            try
            {
                var state = JsonSerializer.SerializeToElement(Window.ExecuteAutomation(
                    "get_state", JsonSerializer.SerializeToElement(new { })));
                for (int i = state.GetProperty("tabs").GetArrayLength() - 1; i >= 0; i--)
                    Window.ExecuteAutomation("close_tab",
                        JsonSerializer.SerializeToElement(new { index = i, discard = true }));
            }
            catch { }
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    // ------------------------------------------------------------------ place_image / set_placement

    [AvaloniaFact]
    public void PlaceImage_Stages_Without_Mutating_Then_SetPlacement_And_Finish_Commits_Once()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-draft-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string fixture = WriteFixture(root, 3, 2, Ink);
            using var s = new Session();
            var doc = s.Doc;
            int history = doc.HI;
            var before = Px.Get(doc.Active.Bmp);

            var staged = Session.State(s.Call("place_image",
                new { path = fixture, target = "new_layer", x = 10, y = 12 }));
            Assert.True(staged.GetProperty("pending").GetBoolean());
            Assert.True(s.Window.HasPlacement);
            Assert.True(s.Window.HasAutomationPendingDraft);
            Assert.Equal(history, doc.HI);
            Assert.Single(doc.Layers);
            Assert.Equal(before, Px.Get(doc.Active.Bmp));
            Assert.False(doc.Dirty);
            Assert.Equal("three", Session.State(s.Window.AutomationPendingEditState()).GetProperty("name").GetString());

            var placed = Session.State(s.Call("set_placement",
                new { x = 20, y = 30, width = 3, height = 2 }));
            Assert.True(placed.GetProperty("pending").GetBoolean());
            Assert.Equal(new SD.RectangleF(20, 30, 3, 2), s.Window.PlacementBounds);

            var finished = Session.State(s.Call("finish_edit", new { }));
            Assert.True(finished.GetProperty("finished").GetBoolean());
            Assert.False(s.Window.HasPlacement);
            Assert.False(s.Window.HasAutomationPendingDraft);
            Assert.Equal(history + 1, doc.HI);
            Assert.Equal(2, doc.Layers.Count);
            Assert.Equal("three", doc.Active.Name);
            Assert.Equal(Ink, doc.Active.Bmp.GetPixel(20, 30).ToArgb());
            Assert.Equal(Ink, doc.Active.Bmp.GetPixel(22, 31).ToArgb());

            doc.Undo();
            Assert.Equal(history, doc.HI);
            Assert.Single(doc.Layers);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [AvaloniaFact]
    public void CancelEdit_Discards_A_Staged_Placement_Without_History_Or_Pixels()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-draft-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string fixture = WriteFixture(root, 4, 4, Ink);
            using var s = new Session();
            var doc = s.Doc;
            int history = doc.HI;
            var before = Px.Get(doc.Active.Bmp);

            s.Call("place_image", new { path = fixture, target = "active_layer", x = 5, y = 5 });
            Assert.True(s.Window.HasPlacement);

            var canceled = Session.State(s.Call("cancel_edit", new { }));
            Assert.True(canceled.GetProperty("canceled").GetBoolean());
            Assert.False(s.Window.HasPlacement);
            Assert.Equal(history, doc.HI);
            Assert.Single(doc.Layers);
            Assert.Equal(before, Px.Get(doc.Active.Bmp));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // ------------------------------------------------------------------ draw_text / update_text

    [AvaloniaFact]
    public void DrawText_Defaults_To_Finish_And_Commits_An_Editable_Layer_Once()
    {
        using var s = new Session();
        var doc = s.Doc;
        int history = doc.HI;

        var result = Session.State(s.Call("draw_text", new
        {
            x = 120, y = 90, text = "Hello", size = 32, font = "Arial",
            color = "#112233", editableLayer = true,
        }));
        Assert.False(result.GetProperty("pending").GetBoolean());
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal("Text", doc.Hist[doc.HI].Name);
        var data = Assert.IsType<TextLayerData>(doc.Active.Settings.Text);
        Assert.Equal("Hello", data.Content);
        Assert.Equal("Hello", doc.Active.Name);
        Assert.Equal(120f, data.X);
        Assert.Equal(90f, data.Y);
        Assert.Equal(32f, data.Size);

        doc.Undo();
        Assert.Equal(history, doc.HI);
        Assert.Single(doc.Layers);
    }

    [AvaloniaFact]
    public void DrawText_FinishFalse_Stages_Then_UpdateText_Moves_And_Finishes_Once()
    {
        using var s = new Session();
        var doc = s.Doc;
        int history = doc.HI;

        var staged = Session.State(s.Call("draw_text", new
        {
            x = 100, y = 80, text = "First", size = 28, font = "Arial",
            editableLayer = true, finish = false,
        }));
        Assert.True(staged.GetProperty("pending").GetBoolean());
        Assert.True(s.Window.HasAutomationTextDraft);
        Assert.Equal(history, doc.HI);
        Assert.Single(doc.Layers);
        Assert.False(doc.Dirty);

        var edit = Session.State(s.Call("update_text", new { text = "Second", x = 40, y = 50 }));
        Assert.True(edit.GetProperty("pending").GetBoolean());
        var pending = Session.State(s.Window.AutomationPendingEditState());
        Assert.Equal(40f, pending.GetProperty("x").GetSingle());
        Assert.Equal(50f, pending.GetProperty("y").GetSingle());

        var finished = Session.State(s.Call("finish_edit", new { }));
        Assert.True(finished.GetProperty("finished").GetBoolean());
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(2, doc.Layers.Count);
        var data = Assert.IsType<TextLayerData>(doc.Active.Settings.Text);
        Assert.Equal("Second", data.Content);
        Assert.Equal(40f, data.X);
        Assert.Equal(50f, data.Y);
    }

    [AvaloniaFact]
    public void CancelEdit_Discards_A_Text_Draft_Without_History_Or_Layers()
    {
        using var s = new Session();
        var doc = s.Doc;
        int history = doc.HI;
        var before = Px.Get(doc.Active.Bmp);

        s.Call("draw_text", new
        {
            x = 60, y = 40, text = "Draft", size = 24, font = "Arial",
            editableLayer = true, finish = false,
        });
        Assert.True(s.Window.HasAutomationTextDraft);

        var canceled = Session.State(s.Call("cancel_edit", new { }));
        Assert.True(canceled.GetProperty("canceled").GetBoolean());
        Assert.False(s.Window.HasAutomationTextDraft);
        Assert.Equal(history, doc.HI);
        Assert.Single(doc.Layers);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
    }

    // ------------------------------------------------------------------ transform_selection

    [AvaloniaFact]
    public void TransformSelection_MovePixels_Stages_Without_Mutating_Then_Finish_Commits()
    {
        using var s = new Session();
        var doc = s.Doc;
        SetupSelection(s);
        int history = doc.HI;
        var mask = doc.Mask;
        var before = Px.Get(doc.Active.Bmp);

        var staged = Session.State(s.Call("transform_selection", new
        {
            x = 270, y = 190, width = 60, height = 60, mode = "move_pixels",
        }));
        Assert.True(staged.GetProperty("pending").GetBoolean());
        Assert.True(s.Window.HasSelectionTransform);
        Assert.Equal(history, doc.HI);
        Assert.Same(mask, doc.Mask);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
        Assert.False(doc.Dirty);
        Assert.Equal("Transform Selected Pixels",
            Session.State(s.Window.AutomationPendingEditState()).GetProperty("name").GetString());

        var finished = Session.State(s.Call("finish_edit", new { }));
        Assert.True(finished.GetProperty("finished").GetBoolean());
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal("Transform Selected Pixels", doc.Hist[doc.HI].Name);
        Assert.Equal(0, doc.Active.Bmp.GetPixel(205, 175).A);
        Assert.Equal(255, doc.Active.Bmp.GetPixel(295, 215).A);
        Assert.Equal(255, doc.Mask[215 * doc.W + 295]);

        doc.Undo();
        Assert.Equal(history, doc.HI);
        Assert.Equal(255, doc.Active.Bmp.GetPixel(205, 175).A);
    }

    [AvaloniaFact]
    public void TransformSelection_Outline_Is_Selection_Only_And_Keeps_Pixels_And_Revision()
    {
        using var s = new Session();
        var doc = s.Doc;
        SetupSelection(s);
        int history = doc.HI;
        long revision = doc.Hist[doc.HI].Revision;
        var before = Px.Get(doc.Active.Bmp);

        var result = Session.State(s.Call("transform_selection", new
        {
            x = 260, y = 200, width = 60, height = 60, mode = "outline", finish = true,
        }));
        Assert.False(result.GetProperty("pending").GetBoolean());
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal("Transform Selection", doc.Hist[doc.HI].Name);
        Assert.Equal(revision, doc.Hist[doc.HI].Revision);
        Assert.Equal(before, Px.Get(doc.Active.Bmp));
        Assert.Equal(0, doc.Mask[175 * doc.W + 205]);
        Assert.Equal(255, doc.Mask[215 * doc.W + 295]);
    }

    // ------------------------------------------------------------------ failures and routing

    [AvaloniaFact]
    public void TransformSelection_Requires_A_Selection_And_Does_Not_Stage()
    {
        using var s = new Session();
        int history = s.Doc.HI;
        Assert.Throws<InvalidOperationException>(() => s.Call("transform_selection", new
        {
            x = 10, y = 10, width = 20, height = 20, mode = "move_pixels",
        }));
        Assert.False(s.Window.HasSelectionTransform);
        Assert.Equal(history, s.Doc.HI);
    }

    [AvaloniaFact]
    public void Mutating_Draft_Commands_Require_No_Pending_Edit_And_Keep_The_Existing_Draft()
    {
        using var s = new Session();
        s.Call("draw_text", new
        {
            x = 30, y = 30, text = "Keep", size = 24, font = "Arial",
            editableLayer = true, finish = false,
        });
        Assert.True(s.Window.HasAutomationTextDraft);

        Assert.Throws<InvalidOperationException>(() => s.Call("place_image", new
        {
            path = "/tmp/gmpdt-unused-fixture.png", target = "new_layer",
        }));
        Assert.True(s.Window.HasAutomationTextDraft);
        Assert.Single(s.Doc.Layers);

        var origin = Session.State(s.Window.AutomationPendingEditState());
        Assert.Throws<InvalidOperationException>(() => s.Call("set_placement", new
        {
            x = 1, y = 2, width = 3, height = 4,
        }));
        var unchanged = Session.State(s.Window.AutomationPendingEditState());
        Assert.Equal(origin.GetProperty("x").GetSingle(), unchanged.GetProperty("x").GetSingle());
        Assert.Equal(origin.GetProperty("y").GetSingle(), unchanged.GetProperty("y").GetSingle());
    }

    [AvaloniaFact]
    public void UpdateText_Requires_A_Text_Draft_And_Unknown_Commands_Are_Not_Routed()
    {
        using var s = new Session();
        Assert.Throws<InvalidOperationException>(() => s.Call("update_text", new { text = "x" }));

        bool handled = s.Window.TryExecuteAutomationDraft("draw_shape",
            JsonSerializer.SerializeToElement(new { }), out var result);
        Assert.False(handled);
        Assert.Null(result);
    }

    // ------------------------------------------------------------------ helpers

    private static void SetupSelection(Session s, int x = 180, int y = 150, int size = 60)
    {
        var doc = s.Doc;
        var pixels = Px.Get(doc.Active.Bmp);
        var mask = new byte[doc.W * doc.H];
        for (int yy = y; yy < y + size; yy++)
            for (int xx = x; xx < x + size; xx++)
            {
                int index = yy * doc.W + xx;
                pixels[index] = Ink;
                mask[index] = 255;
            }
        Px.Set(doc.Active.Bmp, pixels);
        doc.SetSelection(mask, SelMode.Replace);
        doc.Commit("Fixture");
        doc.MarkSaved();
    }

    private static string WriteFixture(string directory, int width, int height, int argb)
    {
        string path = Path.Combine(directory, "three.png");
        using var bitmap = Px.Make(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                bitmap.SetPixel(x, y, SD.Color.FromArgb(argb));
        bitmap.Save(path, SDI.ImageFormat.Png);
        return path;
    }
}
