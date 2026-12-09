// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private void OnTogglePixelGrid(object sender, RoutedEventArgs e)
        {
            view.ShowPixelGrid = !view.ShowPixelGrid;
            this.FindControl<MenuItem>("PixelGridMenu").IsChecked = view.ShowPixelGrid;
        }

        private void OnToggleWorkspacePanels(object sender, RoutedEventArgs e)
        {
            // F6 in WinForms hides/shows the side panels together. The optional Studio
            // controls continue to allow changing each column independently.
            bool showBoth = !StudioToolsVisible || !StudioInspectorVisible;
            SetStudioToolsVisible(showBoth);
            SetStudioInspectorVisible(showBoth);
            view.Focus();
        }

        private void SyncWorkspacePanelsCommand()
        {
            if (this.FindControl<MenuItem>("WorkspacePanelsMenu") is { } item)
                item.IsChecked = StudioToolsVisible && StudioInspectorVisible;
        }
    }
}
