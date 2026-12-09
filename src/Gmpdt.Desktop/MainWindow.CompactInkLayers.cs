// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private void InitializeCompactInkLayers()
    {
        var layersMenu = this.GetLogicalDescendants().OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, "_Layers"));
        if (layersMenu == null) return;

        var inkMenu = new MenuItem { Header = "_Monochrome Ink" };
        var addBinary = InkItem("New 1-bit Ink Layer", document => SetInkMode(document, depth: 1, create: true));
        var addGray = InkItem("New 8-bit Ink Layer", document => SetInkMode(document, depth: 8, create: true));
        var fromAlphaBinary = InkItem("Convert Alpha to 1-bit Ink", document => SetInkMode(document, depth: 1));
        var fromAlphaGray = InkItem("Convert Alpha to 8-bit Ink", document => SetInkMode(document, depth: 8));
        var fromDarkness = InkItem("Extract Dark Lines as 8-bit Ink", document => SetInkMode(document, depth: 8, darkness: true));
        var recolor = InkItem("Set Ink Color from Foreground", RecolorInk);
        var raster = InkItem("Convert Ink to Regular Layer", RasterizeCompactInk);
        foreach (var item in new[] { addBinary, addGray, fromAlphaBinary, fromAlphaGray, fromDarkness, recolor, raster })
            inkMenu.Items.Add(item);
        layersMenu.Items.Add(inkMenu);
        ToolTip.SetTip(inkMenu, "Edit coverage in one color per layer. 1-bit is binary; 8-bit keeps soft alpha.");
        ToolTip.SetTip(fromAlphaBinary, "Pixels with at least 50% alpha become fully opaque in the current foreground color.");
        ToolTip.SetTip(fromAlphaGray, "Keep the current alpha and replace the layer's color with the foreground.");
        ToolTip.SetTip(fromDarkness, "Convert darker pixels to stronger ink coverage; white paper becomes clear.");
        layersMenu.SubmenuOpened += (_, _) => SyncInkMenu();
        inkMenu.SubmenuOpened += (_, _) => SyncInkMenu();
        SyncInkMenu();

        void SyncInkMenu()
        {
            var layer = doc?.Layers.Count > 0 ? doc.Active : null;
            inkMenu.IsEnabled = layer != null;
            addBinary.IsEnabled = addGray.IsEnabled = layer != null;
            fromAlphaBinary.IsEnabled = fromAlphaGray.IsEnabled = fromDarkness.IsEnabled = IsInkConvertible(layer);
            recolor.IsEnabled = raster.IsEnabled = layer?.Ink != null;
        }

        MenuItem InkItem(string name, Action<Document> run)
        {
            var item = new MenuItem { Header = name };
            AutomationProperties.SetName(item, name);
            item.Click += (_, _) =>
            {
                if (doc == null || doc.Layers.Count == 0) return;
                FinishPendingOperation();
                if (doc != null && doc.Layers.Count > 0) run(doc);
            };
            return item;
        }
    }

    private static bool IsInkConvertible(Layer layer) =>
        layer != null && layer.Settings.Text == null && layer.Settings.Shape == null &&
        layer.Settings.Adjustment == null && layer.Settings.ComicPanels == null;

    private void SetInkMode(Document document, int depth, bool create = false, bool darkness = false)
    {
        if (!create && !IsInkConvertible(document.Active)) return;
        if (create)
        {
            document.AddLayer(commit: false);
            document.Active.Name = depth + "-bit Ink";
        }
        var layer = document.Active;
        layer.Ink = CompactInkRaster.FromProjection(layer.Bmp, depth, primary.ToArgb(), darkness, layer.Ink);
        layer.Ink.ProjectOnto(layer.Bmp);
        layer.Frozen = null;
        layer.Dirty = false;
        document.Commit(create ? "New " + depth + "-bit Ink Layer" :
            darkness ? "Extract Dark Lines" : "Convert to " + depth + "-bit Ink", pixels: false);
    }

    private void RecolorInk(Document document)
    {
        var layer = document.Active;
        if (layer.Ink is not { } ink) return;
        var reColored = ink.Recolor(primary.ToArgb());
        if (ReferenceEquals(ink, reColored)) return;
        layer.Ink = reColored;
        reColored.ProjectOnto(layer.Bmp);
        document.Commit("Set Ink Color", pixels: false);
    }

    private static void RasterizeCompactInk(Document document)
    {
        var layer = document.Active;
        if (layer.Ink == null) return;
        layer.Ink = null;
        layer.Dirty = true;
        document.Commit("Convert Ink to Regular Layer", pixels: false);
    }
}
