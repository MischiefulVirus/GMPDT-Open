// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Linq;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class SizeDialogsTests
{
    [AvaloniaFact]
    public void Resize_Uses_Original_Ratio_In_Both_Directions_And_Cancel_Changes_Nothing()
    {
        using var session = new Session(width: 4, height: 2);
        var doc = session.Document;
        int history = doc.HI;
        var dialog = session.Open("Resize");

        var width = Dimension(dialog, "Width");
        var height = Dimension(dialog, "Height");
        var maintain = Field<CheckBox>(dialog);
        var resampling = Field<ComboBox>(dialog);
        Assert.Equal(4m, width.Value);
        Assert.Equal(2m, height.Value);
        Assert.Equal(1m, width.Minimum);
        Assert.Equal(20000m, height.Maximum);
        Assert.Equal(true, maintain.IsChecked);
        Assert.Equal(new[] { "Bicubic", "Bilinear", "Nearest neighbor" }, resampling.Items.Cast<string>());
        Assert.Equal(0, resampling.SelectedIndex);

        width.Value = 9;
        Assert.Equal(4m, height.Value); // 4.5 rounds to even, as in WinForms
        height.Value = 7;
        Assert.Equal(14m, width.Value); // use the original ratio, not 9:4
        height.Value = 20000;
        Assert.Equal(20000m, width.Value); // clamp the linked control
        maintain.IsChecked = false;
        width.Value = 3;
        height.Value = 5;
        Assert.Equal(3m, width.Value);
        Assert.Equal(5m, height.Value);
        Assert.Equal((4, 2), (doc.W, doc.H));
        Assert.Equal(history, doc.HI);
        Assert.False(doc.Dirty);

        Click(dialog, "Cancel");
        Assert.Empty(session.Window.OwnedWindows);
        Assert.Equal((4, 2), (doc.W, doc.H));
        Assert.Equal(history, doc.HI);
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Resize_Uses_Selected_Resampler_And_Is_One_Undoable_Change()
    {
        using var session = new Session(width: 2, height: 1);
        var doc = session.Document;
        var red = Color.FromArgb(255, 231, 24, 42).ToArgb();
        var blue = Color.FromArgb(255, 20, 43, 211).ToArgb();
        Px.Set(doc.Active.Bmp, new[] { red, blue });
        doc.Commit("Colors");
        doc.MarkSaved();
        int history = doc.HI;

        var dialog = session.Open("Resize");
        Dimension(dialog, "Width").Value = 4;
        Field<ComboBox>(dialog).SelectedIndex = 2;

        Click(dialog, "OK");
        Assert.Equal((4, 2), (doc.W, doc.H));
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal("Resize Image", doc.Hist[doc.HI].Name);
        Assert.Equal(new[] { red, red, blue, blue, red, red, blue, blue }, Px.Get(doc.Active.Bmp));
        Assert.True(doc.Dirty);

        doc.Undo();
        Assert.Equal((2, 1), (doc.W, doc.H));
        Assert.Equal(new[] { red, blue }, Px.Get(doc.Active.Bmp));
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Canvas_Size_Offers_Nine_Anchors_And_Moves_Pixels_Without_Resampling()
    {
        using var session = new Session(width: 3, height: 2);
        var doc = session.Document;
        var green = Color.FromArgb(255, 3, 112, 9);
        doc.Active.Bmp.SetPixel(0, 0, green);
        doc.Commit("Marker");
        doc.MarkSaved();
        int history = doc.HI;

        var dialog = session.Open("Canvas Size");
        var anchors = Field<ComboBox>(dialog);
        Assert.Equal(new[] { "Top Left", "Top", "Top Right", "Left", "Center", "Right",
            "Bottom Left", "Bottom", "Bottom Right" }, anchors.Items.Cast<string>());
        Assert.Equal(4, anchors.SelectedIndex);
        Assert.Empty(dialog.GetVisualDescendants().OfType<CheckBox>());
        anchors.SelectedIndex = 8;
        Dimension(dialog, "Width").Value = 7;
        Dimension(dialog, "Height").Value = 5;
        Assert.Equal(history, doc.HI);
        Assert.Equal(green.ToArgb(), doc.Active.Bmp.GetPixel(0, 0).ToArgb());

        Click(dialog, "OK");
        Assert.Equal((7, 5), (doc.W, doc.H));
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal("Canvas Size", doc.Hist[doc.HI].Name);
        Assert.Equal(green.ToArgb(), doc.Active.Bmp.GetPixel(4, 3).ToArgb());
        Assert.Equal(0, doc.Active.Bmp.GetPixel(0, 0).A);

        doc.Undo();
        Assert.Equal((3, 2), (doc.W, doc.H));
        Assert.Equal(green.ToArgb(), doc.Active.Bmp.GetPixel(0, 0).ToArgb());
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public void Confirmation_Cannot_Apply_To_Another_Tab()
    {
        using var session = new Session(width: 5, height: 3);
        var original = session.Document;
        int originalHistory = original.HI;
        var dialog = session.Open("Canvas Size");
        Dimension(dialog, "Width").Value = 10;

        session.Execute("new_image", new { width = 6, height = 8, transparent = true });
        var other = session.Document;
        Assert.NotSame(original, other);
        int otherHistory = other.HI;
        Click(dialog, "OK");

        Assert.Equal((5, 3, originalHistory), (original.W, original.H, original.HI));
        Assert.Equal((6, 8, otherHistory), (other.W, other.H, other.HI));
        Assert.False(original.Dirty);
        Assert.False(other.Dirty);
    }

    private static NumericUpDown Dimension(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<NumericUpDown>().Single(control => AutomationProperties.GetName(control) == name);

    private static T Field<T>(Window dialog) where T : Control =>
        dialog.GetVisualDescendants().OfType<T>().Single();

    private static void Click(Window dialog, string label)
    {
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; }
        internal Document Document => Window.FindControl<DocumentView>("View")!.Document;

        internal Session(int width, int height)
        {
            Window = new MainWindow();
            Window.Show();
            Execute("new_image", new { width, height, transparent = true });
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
        }

        internal JsonElement Execute(string name, object args = null) =>
            JsonSerializer.SerializeToElement(Window.ExecuteAutomation(name, JsonSerializer.SerializeToElement(args ?? new { })));

        internal Window Open(string label)
        {
            var top = Window.GetVisualDescendants().OfType<Menu>().First();
            var image = top.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Image"));
            var item = image.Items.OfType<MenuItem>().Single(entry =>
                entry.Header is string header && header.Replace("_", "").TrimEnd('.', '…') == label);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(Window.OwnedWindows);
            Assert.Equal(label, dialog.Title);
            dialog.CaptureRenderedFrame().Dispose();
            return dialog;
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray())
                dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            int count = Execute("get_state").GetProperty("tabs").GetArrayLength();
            for (int i = count - 1; i >= 0; i--)
                Execute("close_tab", new { index = i, discard = true });
            Window.Close();
        }
    }
}
