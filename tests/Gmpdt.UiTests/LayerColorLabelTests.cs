// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerColorLabelTests
{
    [AvaloniaFact]
    public void LayerMenuSetsAnAccessibleThumbnailSwatchWithoutChangingPixelsAndSupportsClearUndo()
    {
        var window = new MainWindow();
        Document doc = null;
        try
        {
            window.Show();
            doc = window.FindControl<DocumentView>("View")!.Document;
            doc.Active.Name = "Original layer";
            doc.Active.Bmp.SetPixel(2, 3, SD.Color.Fuchsia);
            doc.Touch();
            doc.Commit("Fixture");
            doc.MarkSaved();
            int history = doc.HI;

            Click(window, "Layer color label: Red");
            Assert.Equal(LayerColorLabel.Red, doc.Active.Settings.ColorLabel);
            Assert.Equal("Original layer", doc.Active.Name);
            Assert.Equal(SD.Color.Fuchsia.ToArgb(), doc.Active.Bmp.GetPixel(2, 3).ToArgb());
            Assert.Equal(history + 1, doc.HI);
            Assert.True(doc.Dirty);

            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            var layerList = window.FindControl<ListBox>("LayerList")!;
            Assert.Contains(layerList.GetVisualDescendants().OfType<Border>(), swatch =>
                swatch.IsVisible && AutomationProperties.GetName(swatch) == "Red layer label");

            Click(window, "Layer color label: Red");
            Assert.Equal(history + 1, doc.HI);
            Click(window, "Layer color label: Clear label");
            Assert.Equal(LayerColorLabel.None, doc.Active.Settings.ColorLabel);
            Assert.Equal(history + 2, doc.HI);

            doc.Undo();
            Assert.Equal(LayerColorLabel.Red, doc.Active.Settings.ColorLabel);
            doc.Undo();
            Assert.Equal(LayerColorLabel.None, doc.Active.Settings.ColorLabel);
            Assert.False(doc.Dirty);
            Assert.Equal(SD.Color.Fuchsia.ToArgb(), doc.Active.Bmp.GetPixel(2, 3).ToArgb());
        }
        finally
        {
            doc?.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FolderMenuTouchesOnlyMembersInOneUndoAndLabelsSurviveOraReopen()
    {
        var window = new MainWindow();
        Document doc = null;
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-labels-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            window.Show();
            doc = window.FindControl<DocumentView>("View")!.Document;
            doc.AddLayer(false);
            doc.AddLayer(false);
            var folder = Guid.NewGuid().ToString("N");
            doc.Layers[1].Settings = doc.Layers[1].Settings with
                { FolderId = folder, FolderName = "Ink", ColorLabel = LayerColorLabel.Orange };
            doc.Layers[2].Settings = doc.Layers[2].Settings with { FolderId = folder, FolderName = "Ink" };
            doc.Commit("Fixture", pixels: false);
            int history = doc.HI;

            Click(window, "Folder color label: Purple");
            Assert.Equal(history + 1, doc.HI);
            Assert.Equal(new[] { LayerColorLabel.None, LayerColorLabel.Purple, LayerColorLabel.Purple },
                doc.Layers.Select(layer => layer.Settings.ColorLabel));

            Ora.Save(doc, path);
            using var restored = Ora.Load(path);
            Assert.Equal(new[] { LayerColorLabel.None, LayerColorLabel.Purple, LayerColorLabel.Purple },
                restored.Layers.Select(layer => layer.Settings.ColorLabel));

            doc.Undo();
            Assert.Equal(history, doc.HI);
            Assert.Equal(new[] { LayerColorLabel.None, LayerColorLabel.Orange, LayerColorLabel.None },
                doc.Layers.Select(layer => layer.Settings.ColorLabel));
        }
        finally
        {
            doc?.MarkSaved();
            window.Close();
            File.Delete(path);
        }
    }

    private static void Click(MainWindow window, string command)
    {
        var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Layers"));
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
        window.GetLogicalDescendants().OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == command)
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}
