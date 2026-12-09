// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType CmykIccType = new("ICC color profile")
    {
        Patterns = new[] { "*.icc", "*.icm", "*.ICC", "*.ICM" }
    };
    private static readonly FilePickerFileType CmykPsdType = new("Flattened CMYK Photoshop document")
    {
        Patterns = new[] { "*.psd" }, MimeTypes = new[] { "image/vnd.adobe.photoshop" }
    };
    private bool printProfileDialogOpen;

    private void AddCmykProfileCommands(MenuItem studio)
    {
        var assign = new MenuItem { Header = "Document Print _Profile…" };
        AutomationProperties.SetName(assign, "Document Print Profile");
        assign.Click += OnConfigureCmykPrintProfile;
        var export = new MenuItem { Header = "Export CMYK _PSD…" };
        AutomationProperties.SetName(export, "Export CMYK PSD");
        export.Click += OnExportCmykPsd;
        studio.Items.Add(assign);
        studio.Items.Add(export);
    }

    private async Task<CmykPrintProfile> PickCmykPrintProfileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a CMYK printer ICC profile", AllowMultiple = false, FileTypeFilter = new[] { CmykIccType },
        });
        if (files.Count == 0) return null;
        using var file = files[0];
        string path = file.TryGetLocalPath();
        if (path == null) throw new InvalidDataException("Choose an ICC or ICM file stored on this computer.");
        return await Task.Run(() => new CmykPrintProfile(Path.GetFileName(path), CmykSoftProof.ReadProfile(path)));
    }

    internal async void OnConfigureCmykPrintProfile(object sender, RoutedEventArgs e)
    {
        if (doc == null || windowClosed || printProfileDialogOpen) return;
        printProfileDialogOpen = true;
        var target = doc;
        try
        {
            var select = new Button { Content = "Choose ICC…", IsDefault = true };
            var clear = new Button { Content = "Clear Profile", IsEnabled = target.PrintProfile != null };
            var close = new Button { Content = "Cancel", IsCancel = true };
            var current = new TextBlock { Text = target.PrintProfile?.Name ?? "No destination profile is assigned.",
                TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
            var explanation = new TextBlock
            {
                Text = "The working canvas remains sRGB. This CMYK destination profile is saved with your OpenRaster project " +
                    "and used for soft proof and CMYK PSD export. Assigning it does not recolor any layers.",
                TextWrapping = TextWrapping.Wrap,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right, Children = { select, clear, close } };
            var window = new Window
            {
                Title = "Document Print Profile", Width = 470, SizeToContent = SizeToContent.Height, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel { Margin = new Thickness(18), Spacing = 12, Children = { current, explanation, row } },
            };
            select.Click += (_, _) => window.Close(1);
            clear.Click += (_, _) => window.Close(2);
            close.Click += (_, _) => window.Close(0);
            int choice = await window.ShowDialog<int>(this);
            if (windowClosed || target != doc || choice == 0) return;
            var profile = choice == 1 ? await PickCmykPrintProfileAsync() : null;
            if (windowClosed || target != doc || choice == 1 && profile == null) return;
            SetCmykPrintProfile(target, profile);
        }
        catch (Exception error) when (PrintProfileError(error))
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not set document print profile", error.Message);
        }
        finally { printProfileDialogOpen = false; }
    }

    internal static void SetCmykPrintProfile(Document target, CmykPrintProfile profile)
    {
        if (target.PrintProfile == profile) return;
        target.PrintProfile = profile;
        target.Commit(profile == null ? "Clear print profile" : "Set print profile", pixels: false, keepText: true);
    }

    internal async void OnExportCmykPsd(object sender, RoutedEventArgs e)
    {
        if (doc == null || windowClosed || printProfileDialogOpen) return;
        printProfileDialogOpen = true;
        var target = doc;
        try
        {
            CmykPsdExport.ValidateSize(target.W, target.H);
            var profile = target.PrintProfile ?? await PickCmykPrintProfileAsync();
            if (windowClosed || target != doc || profile == null) return;
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Flattened CMYK PSD (on White)",
                SuggestedFileName = SafeFileName(Path.GetFileNameWithoutExtension(target.Name)),
                DefaultExtension = "psd", FileTypeChoices = new[] { CmykPsdType }, ShowOverwritePrompt = true,
            });
            if (windowClosed || target != doc || file == null) return;
            string path = file.TryGetLocalPath();
            if (path == null || !Path.GetExtension(path).Equals(".psd", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a local filename ending in .psd.");
            if (!string.IsNullOrEmpty(target.FilePath) && Path.GetFullPath(path).Equals(
                Path.GetFullPath(target.FilePath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a different filename to keep the editable source document intact.");

            FinishPendingOperation();
            CmykPsdExport.ValidateSize(target.W, target.H);
            using var snapshot = target.CopyExportComposite();
            await Task.Run(() => CmykPsdExport.Save(snapshot, profile, path));
        }
        catch (Exception error) when (PrintProfileError(error))
        {
            if (!windowClosed) await Dialogs.Info(this, "Could not export CMYK PSD", error.Message);
        }
        finally { printProfileDialogOpen = false; }
    }

    private static bool PrintProfileError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidOperationException or InvalidDataException or ArgumentException or NotSupportedException
        or System.Runtime.InteropServices.ExternalException;
}
