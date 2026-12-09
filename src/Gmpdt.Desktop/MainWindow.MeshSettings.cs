// SPDX-License-Identifier: GPL-3.0-or-later
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool meshSettingsOpen;
    private int meshColumns = 3, meshRows = 3;

    internal async Task ConfigureMeshWarp()
    {
        if (meshSettingsOpen || windowClosed || doc?.Active is not { } layer || layer.Settings.Adjustment != null) return;
        var target = doc;
        bool hasSelection = target.HasSel && !target.SelBounds().IsEmpty &&
            layer.Settings.Text == null && layer.Settings.Shape == null && layer.Settings.ComicPanels == null;
        var columns = MeshKnotField(meshColumns, "Knot columns");
        var rows = MeshKnotField(meshRows, "Knot rows");
        var selected = new CheckBox
        {
            Content = "Selected pixels only",
            IsChecked = hasSelection,
            IsEnabled = hasSelection,
        };
        AutomationProperties.SetName(selected, "Selected pixels only");

        var apply = new Button { Content = "Start Warp", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var panel = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(16),
            Children =
            {
                MeshFieldRow("Knot columns", columns),
                MeshFieldRow("Knot rows", rows),
                selected,
                new TextBlock
                {
                    Text = hasSelection
                        ? "Selected mode leaves artwork outside the existing selection unchanged."
                        : "No raster selection is available. This warp will affect the entire active layer.",
                    TextWrapping = TextWrapping.Wrap,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { apply, cancel },
                },
            },
        };

        var dialog = new Window
        {
            Title = "Mesh Warp",
            Width = 390, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel,
        };
        apply.Click += (_, _) =>
        {
            if (columns.Value is not { } x || rows.Value is not { } y) return;
            dialog.Close((Columns: (int)x, Rows: (int)y, SelectionOnly: selected.IsChecked == true));
        };
        cancel.Click += (_, _) => dialog.Close();

        meshSettingsOpen = true;
        try
        {
            var result = await dialog.ShowDialog<(int Columns, int Rows, bool SelectionOnly)?>(this);
            if (windowClosed || doc != target || doc.Active != layer || result is not { } settings) return;
            (meshColumns, meshRows) = (settings.Columns, settings.Rows);
            StartWarp(false, meshColumns, meshRows, settings.SelectionOnly);
        }
        finally { meshSettingsOpen = false; }
    }

    private static StackPanel MeshFieldRow(string title, NumericUpDown field) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 10,
        Children = { new TextBlock { Text = title, Width = 96, VerticalAlignment = VerticalAlignment.Center }, field },
    };

    private static NumericUpDown MeshKnotField(int value, string name)
    {
        var field = new NumericUpDown
        {
            Minimum = 2, Maximum = 8, Increment = 1, Value = value, FormatString = "0",
            Width = 112, ClipValueToMinMax = true,
        };
        AutomationProperties.SetName(field, name);
        return field;
    }
}
