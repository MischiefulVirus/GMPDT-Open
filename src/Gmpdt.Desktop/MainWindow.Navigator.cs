// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Window navigatorWindow;
    private StudioImageViewport navigatorView;
    private Bitmap navigatorBitmap;
    private Document navigatorDocument;
    private long navigatorRevision = -1;
    private int navigatorWidth, navigatorHeight;

    private void InitializeStudioImageViews()
    {
        var menu = this.GetLogicalDescendants().OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, "_View"));
        if (menu == null) return;
        var navigator = new MenuItem { Header = "Navigator / Second View…" };
        AutomationProperties.SetName(navigator, "Navigator");
        navigator.Click += (_, _) => ShowNavigator();
        menu.Items.Add(navigator);
        AddRepeatPatternPreview(menu);
    }

    internal void ShowNavigator()
    {
        if (windowClosed) return;
        if (navigatorWindow != null)
        {
            navigatorWindow.Activate();
            return;
        }

        var viewport = new StudioImageViewport { Name = "NavigatorViewport" };
        AutomationProperties.SetName(viewport, "Navigator viewport");
        var actions = ImageViewToolbar(viewport);
        var locate = new CheckBox { Content = "Recenter editor", IsChecked = false };
        locate.IsCheckedChanged += (_, _) => viewport.PixelClickEnabled = locate.IsChecked == true;
        actions.Children.Add(locate);
        viewport.PixelClicked += (x, y) =>
        {
            if (doc == null || doc != navigatorDocument) return;
            view.RestoreViewport((view.Zoom,
                view.Bounds.Width / 2 - (x + .5) * view.Zoom,
                view.Bounds.Height / 2 - (y + .5) * view.Zoom));
            UpdateStatus();
            SyncNavigator();
        };

        var window = new Window
        {
            Title = "Navigator / Second View",
            Width = 545, Height = 445, MinWidth = 335, MinHeight = 225,
            ShowInTaskbar = false,
            Content = ImageViewPanel(viewport, actions),
        };
        var refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(125) };
        refresh.Tick += (_, _) =>
        {
            if (window.IsVisible && window.WindowState != WindowState.Minimized)
                SyncNavigator();
        };

        navigatorView = viewport;
        navigatorWindow = window;
        window.Closed += (_, _) => Release();

        try
        {
            SyncNavigator();
            window.Show(this);
            refresh.Start();
        }
        catch
        {
            Release();
            throw;
        }

        void Release()
        {
            refresh.Stop();
            viewport.ShowImage(null, 0, 0);
            if (!ReferenceEquals(navigatorWindow, window)) return;
            navigatorBitmap?.Dispose();
            navigatorBitmap = null;
            navigatorWindow = null;
            navigatorView = null;
            navigatorDocument = null;
            navigatorRevision = -1;
            navigatorWidth = navigatorHeight = 0;
        }
    }

    // Read only. Keep the second view independent of draft overlays, solo view, and selection.
    internal void SyncNavigator()
    {
        if (navigatorView == null || windowClosed) return;
        var active = doc;
        bool switched = !ReferenceEquals(active, navigatorDocument);
        bool geometryChanged = active != null && (navigatorWidth != active.W || navigatorHeight != active.H);
        if (switched || geometryChanged || (active != null && navigatorRevision != active.DisplayRevision))
        {
            var previous = navigatorBitmap;
            navigatorBitmap = active == null ? null : StudioImageViewport.MakePreview(active.Composite(), 1200);
            navigatorWidth = active?.W ?? 0;
            navigatorHeight = active?.H ?? 0;
            navigatorDocument = active;
            navigatorRevision = active?.DisplayRevision ?? -1;
            navigatorView.ShowImage(navigatorBitmap, navigatorWidth, navigatorHeight);
            previous?.Dispose();
            if (switched || geometryChanged) navigatorView.FitImage();
        }

        Rect? locator = active == null || view.Bounds.Width <= 0 || view.Bounds.Height <= 0 || view.Viewport == null
            ? null
            : new Rect(-view.PanX / view.Zoom, -view.PanY / view.Zoom, view.Bounds.Width / view.Zoom, view.Bounds.Height / view.Zoom);
        navigatorView.SetViewportOutline(locator);
    }

    private static Button ImageViewButton(string caption, Action action)
    {
        var button = new Button { Content = caption, HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => action();
        return button;
    }

    private static WrapPanel ImageViewToolbar(StudioImageViewport viewport) => new()
    {
        ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(6),
        Children =
        {
            ImageViewButton("Fit", viewport.FitImage),
            ImageViewButton("Zoom out", () => viewport.ZoomImage(1 / 1.25)),
            ImageViewButton("Zoom in", () => viewport.ZoomImage(1.25)),
            ImageViewButton("Rotate", viewport.RotateClockwise),
            ImageViewButton("Mirror", viewport.Mirror),
        },
    };

    private static DockPanel ImageViewPanel(StudioImageViewport viewport, params Control[] bars)
    {
        var panel = new DockPanel();
        foreach (var bar in bars)
        {
            DockPanel.SetDock(bar, Dock.Top);
            panel.Children.Add(bar);
        }
        panel.Children.Add(viewport);
        return panel;
    }
}
