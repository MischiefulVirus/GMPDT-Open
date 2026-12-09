// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

internal sealed partial class AnimationTimelineWindow
{
    private Panel BuildProjectControls()
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 0) };
        row.Children.Add(MakeButton("Open project…", () => _ = OpenProjectAsync()));
        row.Children.Add(MakeButton("Save project…", () => _ = owner.SaveAnimationProjectInteractiveAsync(this)));
        row.Children.Add(MakeButton("New blank frame", NewBlankFrame));
        row.Children.Add(MakeButton("Edit selected frame", EditSelectedFrame));
        var onion = new CheckBox
        {
            Content = "Onion skin",
            IsChecked = false,
            Margin = new Thickness(4, 0, 0, 4),
        };
        AutomationProperties.SetName(onion, "Show previous and next frames as onion skin while editing");
        onion.IsCheckedChanged += (_, _) => owner.SetAnimationOnionVisible(onion.IsChecked == true);
        row.Children.Add(onion);
        row.Children.Add(MakeButton("Onion settings…", () => _ = owner.ConfigureAnimationOnionAsync(this)));
        return row;
    }

    private void EditSelectedFrame()
    {
        int index = list.SelectedIndex;
        if (index < 0 || index >= timeline.Count) return;
        try
        {
            owner.EditAnimationCel(index);
            RefreshList(index);
        }
        catch (Exception error) { ShowError("Edit frame", error.Message); }
    }

    private void NewBlankFrame()
    {
        try { RefreshList(owner.CreateBlankAnimationCel(DelayValue)); }
        catch (Exception error) { ShowError("New blank frame", error.Message); }
    }

    private async Task OpenProjectAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open animation project",
                AllowMultiple = false,
                FileTypeFilter = MainWindow.AnimationProjectTypes(),
            });
            if (files.Count == 0) return;
            string path = files[0].TryGetLocalPath()
                ?? throw new IOException("Choose an animation project stored on this computer.");
            if (!await owner.ConfirmAnimationTimelineCloseAsync(this)) return;
            using var staged = AnimationTimeline.LoadProject(path);
            owner.ResetAnimationCelLink();
            timeline.AdoptProject(staged);
            RefreshList(0);
        }
        catch (Exception error) { ShowError("Open animation project", error.Message); }
    }

    private async Task ImportApngAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import animated PNG (APNG)",
                AllowMultiple = false,
                FileTypeFilter = ApngTypes(),
            });
            if (files.Count == 0) return;
            string path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a file stored on this computer.");
            int start = timeline.Count;
            int added = AnimationTimeline.ImportApng(path, timeline);
            if (added > 0) RefreshList(start);
        }
        catch (Exception error) { ShowError("Import APNG", error.Message); }
    }

    private static FilePickerFileType[] ApngTypes() =>
        new[] { new FilePickerFileType("Animated PNG") { Patterns = new[] { "*.png", "*.apng" } } };

    private async Task ExportApngAsync()
    {
        if (timeline.Count == 0) return;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export animated PNG (APNG)",
                SuggestedFileName = "Animation",
                DefaultExtension = "png",
                FileTypeChoices = ApngTypes(),
            });
            if (file == null) return;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a destination on this computer.");
            owner.SyncEditedAnimationCel();
            AnimationTimeline.ExportApng(path, timeline);
        }
        catch (Exception error) { ShowError("Export APNG", error.Message); }
    }
}

public sealed partial class MainWindow
{
    private sealed record OpenAnimationCel(Document Document, long Revision);
    private readonly Dictionary<Guid, OpenAnimationCel> animationCels = new();
    private bool animationOnionVisible;
    private bool animationProjectActivated;
    private Bitmap previousCelGhost;
    private Bitmap nextCelGhost;
    private Bitmap firstCelGhost;
    private OnionViewOptions onionViewOptions = OnionViewOptions.Default;

    internal bool AnimationOwnerClosed => windowClosed;
    private bool IsOpenAnimationCel(OpenAnimationCel cel) =>
        documents.Any(tab => tab.Document == cel.Document);
    private bool IsAnimationFrameDocument(Document document) =>
        animationCels.Values.Any(cel => ReferenceEquals(cel.Document, document));
    private static bool CelChanged(OpenAnimationCel cel) =>
        cel.Document.Hist[cel.Document.HI].Revision != cel.Revision;
    private bool HasUnsavedAnimationProject => animationProjectActivated &&
        (animationTimeline?.IsModified == true ||
        animationCels.Values.Any(cel => IsOpenAnimationCel(cel) && CelChanged(cel)));

    internal int CaptureEditableAnimationFrame(int delay, int index = -1)
    {
        if (doc == null) return -1;
        animationProjectActivated = true;
        FinishCanvasDraft();
        EndInteractions();
        CommitLayerOpacity();
        int result = AnimationFrames.CaptureCel(doc, delay, index);
        if (index >= 0 && animationCels.TryGetValue(AnimationFrames[index].Id, out var cel) &&
            !ReferenceEquals(cel.Document, doc)) DetachDeletedAnimationCel(AnimationFrames[index].Id);
        return result;
    }

    internal int CreateBlankAnimationCel(int delay)
    {
        SyncEditedAnimationCel();
        int width = AnimationFrames.Count > 0 ? AnimationFrames[0].Image.Width : doc?.W ?? 800;
        int height = AnimationFrames.Count > 0 ? AnimationFrames[0].Image.Height : doc?.H ?? 600;
        if (width > AnimationTimeline.MaxSide || height > AnimationTimeline.MaxSide)
            throw new InvalidOperationException($"Timeline frames are limited to {AnimationTimeline.MaxSide} pixels per side.");
        using var blank = new Document(width, height, white: false);
        int index = AnimationFrames.CaptureCel(blank, delay);
        EditAnimationCel(index);
        return index;
    }

    internal void EditAnimationCel(int index)
    {
        animationProjectActivated = true;
        Guid id = AnimationFrames[index].Id;
        if (animationCels.TryGetValue(id, out var existing) && IsOpenAnimationCel(existing))
        {
            ActivateDocument(documents.First(tab => tab.Document == existing.Document));
            return;
        }
        SyncEditedAnimationCel();
        var cel = AnimationFrames.OpenCel(index);
        animationCels[id] = new OpenAnimationCel(cel, cel.Hist[cel.HI].Revision);
        AddDocument(cel);
    }

    internal void SyncEditedAnimationCel()
    {
        if (doc != null && IsAnimationFrameDocument(doc))
        {
            FinishCanvasDraft();
            EndInteractions();
            CommitLayerOpacity();
        }
        foreach (var item in animationCels.ToArray())
        {
            if (!IsOpenAnimationCel(item.Value)) animationCels.Remove(item.Key);
            else SyncCel(item.Key, item.Value);
        }
        RefreshOnionNeighbours();
    }

    private void SyncCel(Guid id, OpenAnimationCel cel)
    {
        if (!CelChanged(cel)) return;
        int index = AnimationFrames.FindFrame(id);
        if (index < 0) return;
        AnimationFrames.CaptureCel(cel.Document, AnimationFrames[index].Delay, index);
        animationCels[id] = cel with { Revision = cel.Document.Hist[cel.Document.HI].Revision };
    }

    private bool CloseAnimationFrameDocument(Document document)
    {
        foreach (var item in animationCels)
        {
            if (!ReferenceEquals(item.Value.Document, document)) continue;
            SyncCel(item.Key, item.Value);
            animationCels.Remove(item.Key);
            return true;
        }
        return false;
    }

    internal void DetachDeletedAnimationCel(Guid id)
    {
        if (animationCels.Remove(id)) RefreshOnionNeighbours();
    }

    internal void ResetAnimationCelLink()
    {
        animationCels.Clear();
        RefreshOnionNeighbours();
    }

    internal void SetAnimationOnionVisible(bool enabled)
    {
        animationOnionVisible = enabled;
        RefreshOnionNeighbours();
    }

    internal void RefreshOnionNeighbours()
    {
        previousCelGhost?.Dispose();
        nextCelGhost?.Dispose();
        firstCelGhost?.Dispose();
        previousCelGhost = nextCelGhost = firstCelGhost = null;
        var id = animationOnionVisible && doc != null
            ? animationCels.FirstOrDefault(item => ReferenceEquals(doc, item.Value.Document)).Key
            : Guid.Empty;
        int index = id != Guid.Empty ? animationTimeline?.FindFrame(id) ?? -1 : -1;
        if (index >= 0)
        {
            if (index > 0 && onionViewOptions.Previous)
                previousCelGhost = MakeOnionGhost(animationTimeline[index - 1].Image, onionViewOptions.PreviousRgb);
            if (index + 1 < animationTimeline.Count && onionViewOptions.Next)
                nextCelGhost = MakeOnionGhost(animationTimeline[index + 1].Image, onionViewOptions.NextRgb);
            if (index > 0 && onionViewOptions.FirstFrame)
                firstCelGhost = MakeOnionGhost(animationTimeline[0].Image, onionViewOptions.FirstRgb);
        }
        view.RenderOnionBackground = firstCelGhost != null ? DrawAnimationOnionBackground : null;
        view.RenderOnionSkin = index >= 0 ? DrawAnimationOnions : null;
        view.InvalidateVisual();
    }

    internal static int OnionPixel(int source, int rgb, int opacity, bool removeWhite)
    {
        int alpha = source >>> 24;
        int level = removeWhite
            ? 255 - Math.Min((source >>> 16) & 255, Math.Min((source >>> 8) & 255, source & 255))
            : 255;
        return ((alpha * level * opacity / (255 * 255)) << 24) | (rgb & 0xFFFFFF);
    }

    private Bitmap MakeOnionGhost(SD.Bitmap image, int tint)
    {
        int[] pixels = Px.Get(image);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = OnionPixel(pixels[i], tint, onionViewOptions.Opacity, onionViewOptions.RemoveWhite);
        using var ghost = Px.Make(image.Width, image.Height);
        Px.Set(ghost, pixels);
        using var png = new MemoryStream();
        ghost.Save(png, SDI.ImageFormat.Png);
        png.Position = 0;
        return new Bitmap(png);
    }

    private void DrawAnimationOnionBackground(DrawingContext context, Rect bounds)
    {
        if (firstCelGhost != null && doc != null && IsAnimationFrameDocument(doc))
            context.DrawImage(firstCelGhost, bounds);
    }

    private void DrawAnimationOnions(DrawingContext context, Rect bounds)
    {
        if (doc == null || !IsAnimationFrameDocument(doc)) return;
        if (previousCelGhost != null) context.DrawImage(previousCelGhost, bounds);
        if (nextCelGhost != null) context.DrawImage(nextCelGhost, bounds);
    }

    internal static FilePickerFileType[] AnimationProjectTypes() =>
        new[] { new FilePickerFileType("GMPDT layered animation project") { Patterns = new[] { "*.gmpanim" } } };

    internal async Task<bool> SaveAnimationProjectInteractiveAsync(Window dialogOwner)
    {
        try
        {
            if (AnimationFrames.Count == 0) return true;
            var file = await dialogOwner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save animation project",
                SuggestedFileName = "Animation",
                DefaultExtension = "gmpanim",
                FileTypeChoices = AnimationProjectTypes(),
            });
            if (file == null) return false;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a destination on this computer.");
            SyncEditedAnimationCel();
            AnimationTimeline.SaveProject(path, AnimationFrames);
            foreach (var cel in animationCels.Values.Where(IsOpenAnimationCel))
            {
                cel.Document.MarkSaved();
                RefreshDocumentTab(documents.First(tab => tab.Document == cel.Document));
            }
            UpdateTitle();
            return true;
        }
        catch (Exception error)
        {
            await Dialogs.Info(dialogOwner, "Save animation project", error.Message);
            return false;
        }
    }

    internal async Task<bool> ConfirmAnimationTimelineCloseAsync(Window dialogOwner = null)
    {
        if (!HasUnsavedAnimationProject) return true;
        dialogOwner ??= this;
        var decision = await Dialogs.ConfirmSave(dialogOwner, "the animation project");
        return decision == SaveDecision.Discard ||
            (decision == SaveDecision.Save && await SaveAnimationProjectInteractiveAsync(dialogOwner));
    }
}
