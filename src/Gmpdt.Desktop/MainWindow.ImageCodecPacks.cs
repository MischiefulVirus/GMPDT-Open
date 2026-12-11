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
    private const string CodecInstallWarning =
        "This package contains executable codec code. Only install packages from publishers you trust; the Exchange scan is not a guarantee.";

    private static string DescribePackage(CodecPackageManifest manifest) =>
        $"{manifest.Name} {manifest.Version}" +
        (string.IsNullOrEmpty(manifest.Publisher) ? "" : $" by {manifest.Publisher}") +
        $"\n\nLicense: {(string.IsNullOrEmpty(manifest.License) ? "not stated" : manifest.License)}" +
        $"\nCodecs: {string.Join(", ", manifest.Codecs.Select(c => c.Id))}";

    internal static async Task ReviewImageCodecPackAsync(Window owner, CodecPluginRegistry registry, string path)
    {
        var manifest = CodecPackageIO.ReadManifestPreview(path);
        if (!await Dialogs.Confirm(owner, "Install codec package", $"Install this codec package for this user?\n\n{DescribePackage(manifest)}", resizable: true, warning: CodecInstallWarning)) return;
        try { registry.Install(path); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("already installed", StringComparison.OrdinalIgnoreCase))
        {
            await Dialogs.Info(owner, "Already installed", $"{manifest.Name} {manifest.Version} is already installed. Publish a newer version to update.");
        }
    }

    internal static async Task<bool> InstallDroppedCodecPackAsync(Window owner, CodecPluginRegistry registry, string path)
    {
        registry ??= CodecPluginRegistry.Default;
        if (registry.StartupDisabled)
        {
            await Dialogs.Info(owner, "Image Codec Packs", "Codec packages are disabled for this launch by --no-plugins. Reopen GMPDT normally to manage them.");
            return false;
        }
        try
        {
            var manifest = CodecPackageIO.ReadManifestPreview(path);
            if (!await Dialogs.Confirm(owner, "Install codec package", $"Install this codec package for this user?\n\n{DescribePackage(manifest)}", resizable: true, warning: CodecInstallWarning))
                return false;
            registry.Install(path);
            return true;
        }
        catch (Exception ex)
        {
            await Dialogs.Info(owner, "Could not install codec package", ex.Message);
            return false;
        }
    }

    internal static async Task ShowImageCodecPacksAsync(Window owner, CodecPluginRegistry registry = null)
    {
        registry ??= CodecPluginRegistry.Default;
        if (registry.StartupDisabled)
        {
            await Dialogs.Info(owner, "Image Codec Packs", "Codec packages are disabled for this launch by --no-plugins. Reopen GMPDT normally to manage them.");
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
        var description = new TextBlock { Text = "Packages add formats to File → Open and File → Export. Export writes a flattened copy; ordinary Save will not overwrite an imported original. Packages contain codec code — only install ones you trust.", TextWrapping = TextWrapping.Wrap };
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
            var legacy = CodecPluginRegistry.DetectLegacyManifests(CodecPluginRegistry.DefaultLegacyRoot());
            foreach (var old in legacy)
            {
                var migrate = new Button { Content = "Migrate…", VerticalAlignment = VerticalAlignment.Center };
                var legacyRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                DockPanel.SetDock(migrate, Dock.Right);
                legacyRow.Children.Add(migrate);
                legacyRow.Children.Add(new StackPanel
                {
                    Margin = new Thickness(0, 0, 8, 0),
                    Children = {
                        new TextBlock { Text = old.Name + " (legacy manifest-only pack)", FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = $"From an older GMPDT. It no longer enables: {string.Join(", ", old.CodecIds)}. Install its replacement package to migrate; the old file is kept if migration fails.", TextWrapping = TextWrapping.Wrap },
                    },
                });
                rows.Children.Add(legacyRow);
                migrate.Click += async (_, _) =>
                {
                    try
                    {
                        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                        {
                            Title = "Choose the replacement codec package", AllowMultiple = false,
                            FileTypeFilter = new[] { new FilePickerFileType("GMPDT codec package") { Patterns = new[] { "*.gmpdtcodecs", "*.GMPDTCODECS" } } },
                        });
                        if (files.Count == 0) return;
                        using var item = files[0];
                        var path = item.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
                        var manifest = CodecPackageIO.ReadManifestPreview(path);
                        if (!await Dialogs.Confirm(window, "Migrate codec pack", $"Install the replacement?\n\n{DescribePackage(manifest)}", resizable: true, warning: CodecInstallWarning)) return;
                        registry.MigrateLegacyManifest(old, path);
                        await Dialogs.Info(window, "Migrated", $"{old.Name} was replaced by {manifest.Name} {manifest.Version}.");
                        Refresh();
                    }
                    catch (Exception ex) { await Dialogs.Info(window, "Could not migrate pack", ex.Message); }
                };
            }
            if (packs.Length == 0 && legacy.Length == 0) rows.Children.Add(new TextBlock { Text = "No codec packages installed." });
            foreach (var error in registry.LoadErrors)
                rows.Children.Add(new TextBlock { Text = "Load error: " + error, Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap });
            foreach (var pack in packs)
            {
                var remove = new Button { Content = "Remove", VerticalAlignment = VerticalAlignment.Center };
                var row = new DockPanel();
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var m = pack.Manifest;
                row.Children.Add(new StackPanel
                {
                    Margin = new Thickness(0, 0, 8, 0),
                    Children = {
                        new TextBlock { Text = $"{m.Name} {m.Version}" + (string.IsNullOrEmpty(m.Publisher) ? "" : $" by {m.Publisher}"), FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = string.Join(", ", m.Codecs.Select(c => c.Id)) + (string.IsNullOrEmpty(m.License) ? "" : $" · {m.License}"), TextWrapping = TextWrapping.Wrap },
                    },
                });
                rows.Children.Add(row);
                remove.Click += async (_, _) =>
                {
                    try
                    {
                        if (!await Dialogs.Confirm(window, "Remove codec package", $"Remove {m.Name}? Already-open images will not change and the codecs will stop being available.")) return;
                        registry.Remove(m.Id); Refresh();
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
                    Title = "Install an image codec package", AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("GMPDT codec package") { Patterns = new[] { "*.gmpdtcodecs", "*.GMPDTCODECS" } } },
                });
                if (files.Count == 0) return;
                using var item = files[0];
                var path = item.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
                await ReviewImageCodecPackAsync(window, registry, path);
                Refresh();
            }
            catch (Exception ex) { await Dialogs.Info(window, "Could not install codec package", ex.Message); }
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
