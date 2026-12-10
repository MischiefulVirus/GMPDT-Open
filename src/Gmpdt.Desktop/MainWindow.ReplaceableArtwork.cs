// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    private void OnMarkReplaceableArtwork(object sender, RoutedEventArgs e) => MarkReplaceableArtwork();
    private void OnRemoveArtworkFrame(object sender, RoutedEventArgs e) => RemoveArtworkFrame();

    private async void OnReplaceArtwork(object sender, RoutedEventArgs e)
    {
        var tab = activeTab;
        var document = tab?.Document;
        if (windowClosed || document == null || document.Layers.Count == 0) return;
        int index = document.Cur;
        var layer = document.Active;
        if (layer.Settings.Artwork == null || !CanUseArtworkLayer(layer))
        {
            await Dialogs.Info(this, "Replace artwork", "Choose an ordinary raster layer, then use Layers → Mark as Replaceable Artwork first.");
            return;
        }

        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Replace artwork",
                AllowMultiple = false,
                FileTypeFilter = RasterImportTypes()
            });
            if (files.Count == 0) return;
            using var file = files[0];
            if (!ActiveLayerStillCurrent(tab, document, layer, index)) return;
            var path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Choose a local image file.");
            await ReplaceArtworkFromFileAsync(path);
        }
        catch (Exception error)
        {
            if (!windowClosed && doc == document)
                await Dialogs.Info(this, "Could not replace artwork", error.Message);
        }
    }

    private static bool CanUseArtworkLayer(Layer layer) =>
        layer.Ink == null && !layer.HasClippedCoverage && layer.Settings.Adjustment == null &&
        layer.Settings.Text == null && layer.Settings.Shape == null && layer.Settings.ComicPanels == null &&
        layer.Settings.VectorInk == null;

    internal bool MarkReplaceableArtwork()
    {
        var document = doc;
        if (windowClosed || document == null || document.Layers.Count == 0) return false;
        FinishCanvasDraft();
        var layer = document.Active;
        if (!CanUseArtworkLayer(layer))
        {
            this.FindControl<TextBlock>("StatusLeft").Text = "Replaceable artwork needs an ordinary raster layer.";
            return false;
        }
        if (layer.Settings.Artwork != null) return false;
        var bounds = document.HasSel ? document.SelBounds() : SD.Rectangle.Empty;
        if (bounds.IsEmpty)
            bounds = LayerGroupTransform.FindBounds(Px.Get(layer.Bmp), document.W, document.H);
        if (bounds.IsEmpty) bounds = new SD.Rectangle(0, 0, document.W, document.H);

        layer.Settings = layer.Settings with { Artwork = ArtworkFrame.FromBounds(bounds) };
        document.Commit("Mark Replaceable Artwork", pixels: false);
        view.Refresh();
        this.FindControl<TextBlock>("StatusLeft").Text = "Artwork frame saved. Use Perspective Warp to place it or Replace Artwork to swap it.";
        return true;
    }

    internal bool RemoveArtworkFrame()
    {
        var document = doc;
        if (windowClosed || document == null || document.Layers.Count == 0) return false;
        FinishCanvasDraft();
        var layer = document.Active;
        if (layer.Settings.Artwork == null) return false;
        layer.Settings = layer.Settings.DropArtwork();
        document.Commit("Remove Artwork Frame", pixels: false);
        view.Refresh();
        return true;
    }

    internal async Task<bool> ReplaceArtworkFromFileAsync(string path)
    {
        var tab = activeTab;
        var document = tab?.Document;
        if (windowClosed || document == null || document.Layers.Count == 0 || string.IsNullOrWhiteSpace(path))
            return false;
        int index = document.Cur;
        var layer = document.Active;
        if (layer.Settings.Artwork == null || !CanUseArtworkLayer(layer)) return false;
        EndInteractions();
        FinishCanvasDraft();
        if (!ActiveLayerStillCurrent(tab, document, layer, index) || !CanUseArtworkLayer(layer) ||
            layer.Settings.Artwork is not { } frame || document.HI < 0 || !frame.IsValid()) return false;

        var before = document.Hist[document.HI];
        int width = document.W, height = document.H;
        var prepared = await Task.Run(() =>
        {
            using var source = DocumentIo.OpenLocalRaster(path);
            if ((long)source.Width * source.Height + (long)width * height > 64L * 1024 * 1024)
                throw new InvalidOperationException("The artwork and canvas are too large to replace together. Reduce the size of the replacement image.");
            var output = Px.Make(width, height);
            try { frame.Render(source, output); return output; }
            catch { output.Dispose(); throw; }
        });

        if (!ActiveLayerStillCurrent(tab, document, layer, index) ||
            document.HI < 0 || !ReferenceEquals(before, document.Hist[document.HI]))
        {
            prepared.Dispose();
            return false;
        }
        layer.Bmp.Dispose();
        layer.Bmp = prepared;
        // This explicitly replaces the raw artwork; its separate alpha-lock, mask,
        // layer effects, visibility, opacity, name and blend settings do not change.
        document.Commit("Replace Artwork", preserveLayerAlpha: false);
        view.Refresh();
        return true;
    }
}
