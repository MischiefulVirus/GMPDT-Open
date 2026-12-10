// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    internal static async Task ReviewImageCodecPackAsync(Window owner, ImageCodecRegistry registry, string path)
    {
        var pack = ImageCodecPack.ReadFile(path);
        if (!await Dialogs.Confirm(owner, "Enable image formats", $"Install {pack.Name} for this user?\n\nImport and export: {pack.Description}.")) return;
        if (!registry.Install(pack)) await Dialogs.Info(owner, "Already installed", $"{pack.Name} is already enabled.");
    }

    internal static async Task<bool> InstallDroppedCodecPackAsync(Window owner, ImageCodecRegistry registry, string path)
    {
        registry ??= ImageCodecRegistry.Default;
        if (registry.StartupDisabled)
        {
            await Dialogs.Info(owner, "Image Codec Packs", "Codec packs are disabled for this launch by --no-plugins. Reopen GMPDT normally to manage them.");
            return false;
        }
        try
        {
            var pack = ImageCodecPack.ReadFile(path);
            if (!await Dialogs.Confirm(owner, "Enable image formats", $"Install {pack.Name} for this user?\n\nImport and export: {pack.Description}."))
                return false;
            if (!registry.Install(pack))
            {
                await Dialogs.Info(owner, "Already installed", $"{pack.Name} is already enabled.");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            await Dialogs.Info(owner, "Could not install codec pack", ex.Message);
            return false;
        }
    }

    internal static async Task ShowImageCodecPacksAsync(Window owner, ImageCodecRegistry registry = null)
    {
        registry ??= ImageCodecRegistry.Default;
        if (registry.StartupDisabled)
        {
            await Dialogs.Info(owner, "Image Codec Packs", "Codec packs are disabled for this launch by --no-plugins. Reopen GMPDT normally to manage them.");
            return;
        }
        var window = new Window
        {
            Title = "Image Codec Packs", Width = 520, Height = 400, MinWidth = 340, MinHeight = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var rows = new StackPanel { Spacing = 8 };
        var install = new Button { Content = "Install Pack…" };
        var close = new Button { Content = "Close", IsCancel = true };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { install, close } };
        var description = new TextBlock { Text = "Packs add formats to File → Open and File → Export. Export writes a flattened copy; ordinary Save will not overwrite an imported original.", TextWrapping = TextWrapping.Wrap };
        var body = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        DockPanel.SetDock(description, Dock.Top);
        DockPanel.SetDock(actions, Dock.Bottom);
        body.Children.Add(description); body.Children.Add(actions);
        body.Children.Add(new ScrollViewer { Margin = new Thickness(0, 12), Content = rows });
        window.Content = body;

        void Refresh()
        {
            rows.Children.Clear();
            var packs = registry.List();
            if (packs.Length == 0) rows.Children.Add(new TextBlock { Text = "No codec packs installed." });
            foreach (var pack in packs)
            {
                var remove = new Button { Content = "Remove", VerticalAlignment = VerticalAlignment.Center };
                var row = new DockPanel();
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(new StackPanel
                {
                    Margin = new Thickness(0, 0, 8, 0),
                    Children = {
                        new TextBlock { Text = pack.Name, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = pack.Description, TextWrapping = TextWrapping.Wrap },
                    },
                });
                rows.Children.Add(row);
                remove.Click += async (_, _) =>
                {
                    try
                    {
                        if (!await Dialogs.Confirm(window, "Remove codec pack", $"Remove {pack.Name}? Already-open images will not change.")) return;
                        registry.Remove(pack); Refresh();
                    }
                    catch (Exception ex) { await Dialogs.Info(window, "Could not remove pack", ex.Message); }
                };
            }
        }
        install.Click += async (_, _) =>
        {
            try
            {
                var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Install an image codec pack", AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("GMPDT codec pack") { Patterns = new[] { "*.gmpdtcodecs", "*.GMPDTCODECS" } } },
                });
                if (files.Count == 0) return;
                using var item = files[0];
                var path = item.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
                await ReviewImageCodecPackAsync(window, registry, path);
                Refresh();
            }
            catch (Exception ex) { await Dialogs.Info(window, "Could not install codec pack", ex.Message); }
        };
        close.Click += (_, _) => window.Close();
        DragDrop.SetAllowDrop(window, true);
        window.AddHandler(DragDrop.DragEnterEvent, (_, e) =>
        {
            e.DragEffects = HasFileDropPayload(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        window.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = HasFileDropPayload(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        window.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            e.Handled = true;
            string[] paths = GetLocalDropPaths(e.DataTransfer)
                .Where(IsDroppedCodecPack)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            e.DragEffects = paths.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            if (paths.Length == 0) return;
            await Task.Yield();
            foreach (string path in paths)
            {
                if (await InstallDroppedCodecPackAsync(window, registry, path))
                    Refresh();
            }
        });
        Refresh();
        await window.ShowDialog(owner);
    }
}
