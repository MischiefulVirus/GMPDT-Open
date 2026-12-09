// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Window patternWindow;
    private PatternPreviewViewport patternViewport;
    private TextBlock patternSource;
    private Bitmap patternBitmap;
    private Document patternDocument;
    private long patternRevision = -1;
    private int patternWidth, patternHeight;

    private void AddRepeatPatternPreview(MenuItem viewMenu)
    {
        var command = new MenuItem { Header = "Repeat Pattern _Preview…" };
        AutomationProperties.SetName(command, "Repeat Pattern Preview");
        command.Click += (_, _) => ShowRepeatPatternPreview();
        viewMenu.Items.Add(command);
    }

    private void ShowRepeatPatternPreview()
    {
        if (windowClosed) return;
        if (patternWindow != null)
        {
            patternWindow.Activate();
            return;
        }

        var viewport = new PatternPreviewViewport();
        AutomationProperties.SetName(viewport, "Repeated canvas");
        var mode = new ComboBox { ItemsSource = new[] { "Tile", "Half-drop" }, SelectedIndex = 0 };
        AutomationProperties.SetName(mode, "Repeat mode");
        var count = new ComboBox { ItemsSource = new[] { "2 × 2", "3 × 3", "4 × 4" }, SelectedIndex = 1 };
        AutomationProperties.SetName(count, "Repeat grid");
        var guides = new CheckBox { Content = "Show tile edges" };
        var source = new TextBlock { Margin = new Thickness(8, 4), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        var actions = new WrapPanel
        {
            ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(8, 8, 8, 0),
            Children =
            {
                new TextBlock { Text = "Repeat mode", VerticalAlignment = VerticalAlignment.Center }, mode,
                new TextBlock { Text = "Grid", VerticalAlignment = VerticalAlignment.Center }, count,
                guides,
            }
        };
        var panel = new DockPanel();
        DockPanel.SetDock(actions, Dock.Top);
        DockPanel.SetDock(source, Dock.Top);
        panel.Children.Add(actions);
        panel.Children.Add(source);
        panel.Children.Add(viewport);

        var window = new Window
        {
            Title = "Repeat Pattern Preview",
            Width = 605, Height = 515, MinWidth = 345, MinHeight = 250,
            ShowInTaskbar = false, Content = panel,
        };

        void SetOptions() => viewport.SetPattern(Math.Max(0, count.SelectedIndex) + 2,
            mode.SelectedIndex == 1, guides.IsChecked == true);
        SetOptions();
        mode.SelectionChanged += (_, _) => SetOptions();
        count.SelectionChanged += (_, _) => SetOptions();
        guides.IsCheckedChanged += (_, _) => SetOptions();

        // Refresh from the active document, but never update it or allocate a
        // separate bitmap per repeat. Stop polling when the window is closed.
        var refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
        refresh.Tick += (_, _) =>
        {
            if (window.IsVisible && window.WindowState != WindowState.Minimized)
                SyncRepeatPatternPreview();
        };
        void Release()
        {
            refresh.Stop();
            if (!ReferenceEquals(patternWindow, window)) return;
            viewport.SetImage(null, 0, 0);
            patternBitmap?.Dispose();
            patternBitmap = null;
            patternWindow = null;
            patternViewport = null;
            patternSource = null;
            patternDocument = null;
            patternRevision = -1;
            patternWidth = patternHeight = 0;
        }

        patternWindow = window;
        patternViewport = viewport;
        patternSource = source;
        window.Closed += (_, _) => Release();
        try
        {
            SyncRepeatPatternPreview();
            window.Show(this);
            refresh.Start();
        }
        catch
        {
            Release();
            throw;
        }
    }

    internal void SyncRepeatPatternPreview()
    {
        if (patternViewport == null || windowClosed) return;
        var active = doc;
        if (ReferenceEquals(active, patternDocument) &&
            (active == null || (patternRevision == active.DisplayRevision &&
                patternWidth == active.W && patternHeight == active.H)))
        {
            patternSource.Text = active == null ? "Open a document to check its repeat." :
                $"{active.Name} · {active.W} × {active.H} px · preview only";
            return;
        }

        var next = active == null ? null : StudioImageViewport.MakePreview(active.Composite(), 768);
        var previous = patternBitmap;
        patternBitmap = next;
        patternDocument = active;
        patternRevision = active?.DisplayRevision ?? -1;
        patternWidth = active?.W ?? 0;
        patternHeight = active?.H ?? 0;
        patternViewport.SetImage(next, patternWidth, patternHeight);
        patternSource.Text = active == null ? "Open a document to check its repeat." :
            $"{active.Name} · {active.W} × {active.H} px · preview only";
        previous?.Dispose();
    }
}
