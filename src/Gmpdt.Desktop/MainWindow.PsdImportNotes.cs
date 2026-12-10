// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private void SyncPsdImportNotice()
    {
        var button = this.FindControl<Button>("PsdImportNotice");
        if (button == null) return;
        var report = LayeredPsd.GetImportReport(doc);
        button.Content = report?.CompositeOnly == true ? "PSD: single image" : "PSD import notes";
        button.IsVisible = report != null;
    }

    private async void OnShowPsdImportNotes(object sender, RoutedEventArgs e)
    {
        var report = LayeredPsd.GetImportReport(doc);
        if (report == null || windowClosed) return;
        string summary = report.CompositeOnly
            ? "You can edit the pixels in this tab, but there is no Photoshop layer stack to edit."
            : "This tab contains editable RGB pixels and supported layers.";
        string text = summary + " Keep the original PSD and save edits to a separate OpenRaster or PSD file.\n\n• " +
            string.Join("\n\n• ", report.Notes);
        var content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        var scroll = new ScrollViewer { Content = content, Padding = new Thickness(0, 0, 10, 0) };
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right };
        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto"),
            RowSpacing = 12, Margin = new Thickness(18), Children = { scroll, ok } };
        Grid.SetRow(ok, 1);
        var window = new Window
        {
            Title = "PSD Import Notes", Width = 520, Height = 360, MinWidth = 360, MinHeight = 230,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Content = layout,
        };
        ok.Click += (_, _) => window.Close();
        await window.ShowDialog(this);
    }
}
