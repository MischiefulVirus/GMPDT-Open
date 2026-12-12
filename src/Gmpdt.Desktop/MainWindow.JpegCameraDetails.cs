// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    // No global preference: revealing these strings requires a fresh choice for this export.
    internal async Task<(int Quality, bool IncludeCameraDetails)?> ChooseJpegExportOptionsAsync(Document source, string output)
    {
        if (!DocumentIo.IsJpegExport(output)) return (ImageCodecs.DefaultJpegQuality, false);
        var details = JpegSourceProtection.CameraDetails(source);
        var quality = new NumericUpDown
        {
            Minimum = 1, Maximum = 100, Increment = 1, FormatString = "0",
            Value = ImageCodecs.DefaultJpegQuality, ClipValueToMinMax = true,
        };
        AutomationProperties.SetName(quality, "JPEG quality");
        var share = new CheckBox { Content = "Include camera make, model and lens model", IsChecked = false };
        AutomationProperties.SetName(share, "Include camera details");
        var body = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        body.Children.Add(new TextBlock { Text = "JPEG quality (1–100)" });
        body.Children.Add(quality);
        body.Children.Add(new TextBlock { Text = "Lower quality uses more compression and usually makes a smaller file.", TextWrapping = TextWrapping.Wrap });
        if (details != null)
        {
            body.Children.Add(new TextBlock { Text = "Camera details are off by default. If included, these are the exact values saved in this JPEG:", TextWrapping = TextWrapping.Wrap });
            void Add(string label, string? value)
            {
                if (value != null) body.Children.Add(new TextBlock { Text = label + ": " + value, TextWrapping = TextWrapping.Wrap });
            }
            Add("Camera make", details.Make); Add("Camera model", details.Model); Add("Lens model", details.Lens);
            body.Children.Add(share);
            body.Children.Add(new TextBlock { Text = "GPS, serial numbers, dates, comments, thumbnails and other source tags are not copied.", TextWrapping = TextWrapping.Wrap });
        }
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var export = new Button { Content = "Export JPEG", IsDefault = true };
        body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, export },
        });
        var dialog = new Window
        {
            Title = "JPEG export options", Width = 445, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = body,
        };
        cancel.Click += (_, _) => dialog.Close();
        export.Click += (_, _) => dialog.Close(((int)(quality.Value ?? ImageCodecs.DefaultJpegQuality), share.IsChecked == true));
        return await dialog.ShowDialog<(int Quality, bool IncludeCameraDetails)?>(this);
    }
}
