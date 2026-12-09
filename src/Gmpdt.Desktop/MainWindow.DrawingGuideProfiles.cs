// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool guideProfileDialogOpen;
    internal DrawingGuideProfileStore? GuideProfileStore { get; set; }

    internal async Task ShowDrawingGuideProfiles()
    {
        if (guideProfileDialogOpen || windowClosed || doc == null || ActiveDrawingGuides is not { } guides) return;
        Document target = doc;
        var directory = StudioProfileStore.ResolveDirectory();
        var store = GuideProfileStore ?? (directory == null ? null
            : new DrawingGuideProfileStore(Path.Combine(directory, "drawing-guide-presets.json")));
        if (store == null) { await Dialogs.Info(this, "Drawing guide presets", "Could not find a local settings folder."); return; }

        var name = new TextBox { Watermark = "New preset name", MaxLength = DrawingGuideProfileStore.MaxName };
        AutomationProperties.SetName(name, "Guide preset name");
        var list = new ListBox { MinHeight = 100, MaxHeight = 220 };
        AutomationProperties.SetName(list, "Saved guide presets");
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 28 };
        var save = new Button { Content = "Save Current Guides" };
        var apply = new Button { Content = "Apply", IsDefault = true, IsEnabled = false };
        var remove = new Button { Content = "Delete Preset", IsEnabled = false };
        var applyCamera = new Button { Content = "Apply Camera Only", IsEnabled = false };
        var close = new Button { Content = "Close", IsCancel = true };
        var layout = new StackPanel { Margin = new Thickness(16), Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Save guides, rulers, and the 3D scene as a reusable layout. Apply replaces the saved guide types; Apply Camera Only keeps the current scene objects.",
                    TextWrapping = TextWrapping.Wrap },
                name, save, list, message,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { apply, applyCamera, remove, close } },
            } };
        var dialog = new Window { Title = "Drawing Guide Presets", Width = 540, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = layout };
        IReadOnlyList<DrawingGuideProfile> saved = Array.Empty<DrawingGuideProfile>();
        list.SelectionChanged += (_, _) =>
        {
            apply.IsEnabled = remove.IsEnabled = list.SelectedItem is string;
            applyCamera.IsEnabled = guides.Scene != null &&
                saved.Any(profile => profile.Name == list.SelectedItem as string && profile.Scene != null);
        };

        void Reload(string? select = null)
        {
            saved = store.List();
            var names = saved.Select(profile => profile.Name).ToArray();
            list.ItemsSource = names;
            list.SelectedItem = select != null && names.Contains(select) ? select : null;
        }

        void TryRun(Action work)
        {
            try { message.Text = ""; work(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
                InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                message.Text = error.Message;
            }
        }

        save.Click += (_, _) => TryRun(() =>
        {
            if (doc != target) return;
            var profile = DrawingGuideProfile.Capture(name.Text ?? "", guides, target.W, target.H);
            store.Add(profile);
            Reload(profile.Name);
            name.Text = "";
        });
        apply.Click += (_, _) => TryRun(() =>
        {
            if (doc != target || list.SelectedItem is not string selected) return;
            var profile = store.List().FirstOrDefault(item => item.Name == selected);
            if (profile == null) { Reload(); return; }
            CancelDrawingGuidePlacement();
            profile.ApplyTo(guides, target.W, target.H);
            view.InvalidateVisual();
            dialog.Close();
        });
        applyCamera.Click += (_, _) => TryRun(() =>
        {
            if (doc != target || guides.Scene is not { } existing || list.SelectedItem is not string selected) return;
            if (saved.FirstOrDefault(item => item.Name == selected)?.Scene is not { } presetScene) return;
            CancelDrawingGuidePlacement();
            guides.Scene = existing with { Camera = presetScene.Camera };
            guides.Visible = true;
            view.InvalidateVisual();
            dialog.Close();
        });
        remove.Click += (_, _) => TryRun(() =>
        {
            if (list.SelectedItem is string selected && store.Remove(selected))
            {
                Reload();
                message.Text = $"Deleted guide preset: {selected}";
            }
        });
        close.Click += (_, _) => dialog.Close();

        guideProfileDialogOpen = true;
        try
        {
            TryRun(() => Reload());
            await dialog.ShowDialog(this);
        }
        finally { guideProfileDialogOpen = false; }
    }
}
