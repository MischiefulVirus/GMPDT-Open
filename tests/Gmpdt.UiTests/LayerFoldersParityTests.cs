// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerFoldersParityTests
{
    [AvaloniaFact]
    public async Task CreateFolder_TrimsNameAndGroupsOnlyActiveAndBelow_InOneUndo()
    {
        using var s = new Session("bottom", "below", "active", "top");
        var d = s.Document;
        d.Cur = 2;
        d.Commit("Active layer fixture", false);
        int history = d.HI;

        var create = s.Window.CreateLayerFolderAsync();
        var dialog = s.Dialog("New layer folder");
        var field = Find<TextBox>(dialog, "Name");
        Assert.Equal("Layer Folder", field.Text);
        Assert.Equal(100, field.MaxLength);
        field.Text = "  Ink lines  ";
        Click(dialog, "OK");
        await create.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Create Layer Folder", d.Hist[d.HI].Name);
        Assert.Equal(history + 1, d.HI);
        Assert.Equal(2, d.Cur);
        var id = d.Layers[2].Settings.FolderId;
        Assert.False(string.IsNullOrEmpty(id));
        Assert.Equal(id, d.Layers[1].Settings.FolderId);
        Assert.Equal("Ink lines", d.Layers[1].Settings.FolderName);
        Assert.Equal("Ink lines", d.Layers[2].Settings.FolderName);
        Assert.Null(d.Layers[0].Settings.FolderId);
        Assert.Null(d.Layers[3].Settings.FolderId);

        d.Undo();
        Assert.Equal(history, d.HI);
        Assert.All(d.Layers, layer => Assert.Null(layer.Settings.FolderId));
    }

    [AvaloniaFact]
    public async Task CreateFolder_CancelAndInvalidTargetsDoNotCommit_BlankAcceptUsesDefaultName()
    {
        using var s = new Session("below", "active");
        var d = s.Document;
        int history = d.HI;

        d.Cur = 0;
        await s.Window.CreateLayerFolderAsync();
        Assert.Empty(s.Window.OwnedWindows);
        Assert.Equal(history, d.HI);

        d.Cur = 1;
        var cancel = s.Window.CreateLayerFolderAsync();
        Click(s.Dialog("New layer folder"), "Cancel");
        await cancel.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(history, d.HI);
        Assert.All(d.Layers, layer => Assert.Null(layer.Settings.FolderId));

        var accept = s.Window.CreateLayerFolderAsync();
        var dialog = s.Dialog("New layer folder");
        Find<TextBox>(dialog, "Name").Text = "   ";
        Click(dialog, "OK");
        await accept.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(d.Layers, layer => Assert.Equal("Layer Folder", layer.Settings.FolderName));

        history = d.HI;
        var invalid = s.Window.CreateLayerFolderAsync();
        Click(s.Dialog("Create folder"), "OK");
        await invalid.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(history, d.HI);
    }

    [AvaloniaFact]
    public async Task CreateFolder_AbandonsDialogResultWhenActiveLayerChanges()
    {
        using var s = new Session("bottom", "below", "active");
        var command = s.Window.CreateLayerFolderAsync();
        var dialog = s.Dialog("New layer folder");
        int history = s.Document.HI;

        // Simulate an external change while the editor's main window is modal-blocked.
        s.Document.Cur = 1;
        Click(dialog, "OK");
        await command.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(history, s.Document.HI);
        Assert.All(s.Document.Layers, layer => Assert.Null(layer.Settings.FolderId));
    }

    [AvaloniaFact]
    public void ToggleVisibility_AndUngroup_OperateOnEveryMemberButNeverOnOtherLayers()
    {
        using var s = new Session("A", "outside", "B");
        var d = s.Document;
        SetFolder(d.Layers[0], "ink");
        SetFolder(d.Layers[2], "ink");
        d.Layers[2].Visible = false;
        d.Commit("Folder fixture", false);
        int history = d.HI;

        s.Window.ToggleFolderVisibility();
        Assert.Equal(history + 1, d.HI);
        Assert.Equal("Layer Folder Visibility", d.Hist[d.HI].Name);
        Assert.Equal(new[] { false, true, false }, d.Layers.Select(layer => layer.Visible));
        s.Window.ToggleFolderVisibility();
        Assert.All(d.Layers, layer => Assert.True(layer.Visible));

        s.Window.UngroupLayerFolder();
        Assert.Equal(history + 3, d.HI);
        Assert.Equal("Ungroup Layer Folder", d.Hist[d.HI].Name);
        Assert.All(d.Layers, layer =>
        {
            Assert.Null(layer.Settings.FolderId);
            Assert.Null(layer.Settings.FolderName);
        });
        d.Undo();
        Assert.Equal(new[] { "ink", null, "ink" }, d.Layers.Select(layer => layer.Settings.FolderId));
    }

    [AvaloniaFact]
    public async Task MoveFolder_CrossesEntireNeighborFolderAndKeepsTheActiveMember()
    {
        using var s = new Session("a1", "a2", "b1", "b2", "b3", "top");
        var d = s.Document;
        foreach (var layer in d.Layers.Take(2)) SetFolder(layer, "A");
        foreach (var layer in d.Layers.Skip(2).Take(3)) SetFolder(layer, "B");
        d.Cur = 1;
        d.Commit("Folder fixture", false);
        int history = d.HI;
        var selected = d.Active;

        await s.Window.MoveLayerFolderAsync(1);
        Assert.Equal(new[] { "b1", "b2", "b3", "a1", "a2", "top" }, d.Layers.Select(layer => layer.Name));
        Assert.Same(selected, d.Active);
        Assert.Equal(4, d.Cur);
        Assert.Equal(history + 1, d.HI);
        Assert.Equal("Move Layer Folder", d.Hist[d.HI].Name);

        await s.Window.MoveLayerFolderAsync(1);
        Assert.Equal(new[] { "b1", "b2", "b3", "top", "a1", "a2" }, d.Layers.Select(layer => layer.Name));
        history = d.HI;
        await s.Window.MoveLayerFolderAsync(1);
        Assert.Equal(history, d.HI);
        await s.Window.MoveLayerFolderAsync(-1);
        Assert.Equal(4, d.Cur);
        Assert.Same(selected, d.Active);
        d.Undo();
        Assert.Equal(5, d.Cur);
        Assert.Equal("a2", d.Active.Name);
    }

    [AvaloniaFact]
    public async Task MoveFolder_RejectsNonAdjacentMembersWithoutChangingHistory()
    {
        using var s = new Session("a1", "outside", "a2");
        var d = s.Document;
        SetFolder(d.Layers[0], "A");
        SetFolder(d.Layers[2], "A");
        d.Commit("Folder fixture", false);
        int history = d.HI;

        var command = s.Window.MoveLayerFolderAsync(-1);
        Click(s.Dialog("Move folder"), "OK");
        await command.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(history, d.HI);
        Assert.Equal(new[] { "a1", "outside", "a2" }, d.Layers.Select(layer => layer.Name));
    }

    [AvaloniaFact]
    public async Task OffsetFolder_MovesOnlyMemberRastersAndTextAndShapePoints_InOneUndo()
    {
        using var s = new Session("outside", "shape", "text", "adjustment");
        var d = s.Document;
        foreach (var layer in d.Layers.Skip(1)) SetFolder(layer, "ink");
        var shape = d.Layers[1];
        var text = d.Layers[2];
        var adjustment = d.Layers[3];
        var geometry = new float[] { 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 30, 40, 17, 18 };
        shape.Settings = shape.Settings with { Shape = new ShapeLayerData(4, 0, 0, 2, 0, 0, true, false, 7, 8, 2, 2, geometry) };
        text.Settings = text.Settings with { Text = new TextLayerData("Ink", 4, 5, "Arial", 24, 0, 0, -1, true, 0, 0, 0, 0, false) };
        adjustment.Settings = adjustment.Settings with { Adjustment = new LiveAdjustment("Invert Colors", Array.Empty<double>()) };
        var untouchedRaster = adjustment.Bmp;
        shape.Bmp.SetPixel(7, 8, SD.Color.Red);
        text.Bmp.SetPixel(4, 5, SD.Color.Blue);
        d.Layers[0].Bmp.SetPixel(0, 0, SD.Color.Magenta);
        foreach (var layer in d.Layers) layer.Dirty = true;
        d.Commit("Folder fixture", false);
        int history = d.HI;

        var cancel = s.Window.OffsetLayerFolderAsync();
        Click(s.Dialog("Offset layer folder"), "Cancel");
        await cancel.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(history, d.HI);

        var noop = s.Window.OffsetLayerFolderAsync();
        Click(s.Dialog("Offset layer folder"), "OK");
        await noop.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(history, d.HI);

        var command = s.Window.OffsetLayerFolderAsync();
        var dialog = s.Dialog("Offset layer folder");
        Find<NumericUpDown>(dialog, "Horizontal pixels").Value = 6;
        Find<NumericUpDown>(dialog, "Vertical pixels").Value = -3;
        Click(dialog, "OK");
        await command.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(history + 1, d.HI);
        Assert.Equal("Offset Layer Folder", d.Hist[d.HI].Name);
        Assert.Same(adjustment, d.Active);
        Assert.Same(untouchedRaster, adjustment.Bmp);
        Assert.Equal(SD.Color.Magenta.ToArgb(), d.Layers[0].Bmp.GetPixel(0, 0).ToArgb());
        Assert.Equal(SD.Color.Red.ToArgb(), shape.Bmp.GetPixel(13, 5).ToArgb());
        Assert.Equal(0, shape.Bmp.GetPixel(7, 8).A);
        Assert.Equal(SD.Color.Blue.ToArgb(), text.Bmp.GetPixel(10, 2).ToArgb());
        Assert.Equal((10f, 2f), (text.Settings.Text.X, text.Settings.Text.Y));
        Assert.Equal((13f, 5f), (shape.Settings.Shape.X, shape.Settings.Shape.Y));
        Assert.Equal(new float[] { 13, 5, 15, 7, 17, 9, 19, 11, 21, 13, 30, 40, 23, 15 },
            shape.Settings.Shape.Geometry);
        Assert.Equal(7f, geometry[0]);

        d.Undo();
        Assert.Equal(SD.Color.Red.ToArgb(), d.Layers[1].Bmp.GetPixel(7, 8).ToArgb());
        Assert.Equal(geometry, d.Layers[1].Settings.Shape.Geometry);
        Assert.Equal((4f, 5f), (d.Layers[2].Settings.Text.X, d.Layers[2].Settings.Text.Y));
    }

    private static void SetFolder(Layer layer, string id) =>
        layer.Settings = layer.Settings with { FolderId = id, FolderName = id + " Folder" };

    private static T Find<T>(Window dialog, string label) where T : Control =>
        Assert.Single(dialog.GetVisualDescendants().OfType<T>(), item => AutomationProperties.GetName(item) == label);

    private static void Click(Window dialog, string text) =>
        Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), item => Equals(item.Content, text))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new();
        internal Document Document { get; }

        internal Session(params string[] layers)
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Document = Window.FindControl<DocumentView>("View")!.Document;
            Document.Active.Name = layers[0];
            foreach (var name in layers.Skip(1))
            {
                Document.AddLayer(false);
                Document.Active.Name = name;
            }
            Document.Commit("Layer fixture", false);
            Document.MarkSaved();
        }

        internal Window Dialog(string title)
        {
            Dispatcher.UIThread.RunJobs();
            return Assert.Single(Window.OwnedWindows, dialog => dialog.Title == title);
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Document.MarkSaved();
            Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
