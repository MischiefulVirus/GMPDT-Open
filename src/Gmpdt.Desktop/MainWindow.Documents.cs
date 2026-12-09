// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private const double DocumentSelectWidth = 164;
        private const double DocumentCloseWidth = 25;

        private sealed class EditorTab(Document document)
        {
            public Document Document { get; } = document;
            public Border Container { get; set; }
            public TextBlock Caption { get; } = new()
            {
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            };
            public Image Thumbnail { get; } = new() { Width = 38, Height = 30 };
            public Button SelectButton { get; set; }
            public Button CloseButton { get; set; }
            public (double Zoom, double PanX, double PanY)? Viewport { get; set; }
            public long ThumbnailRevision { get; set; } = -1;

            public void Dispose()
            {
                (Thumbnail.Source as Bitmap)?.Dispose();
                Thumbnail.Source = null;
                Document.Dispose();
            }
        }

        private readonly List<EditorTab> documents = new();
        private EditorTab activeTab;
        private bool tabDialogOpen;
        private bool approvedWindowClose;
        private bool windowClosed;

        private void AddDocument(Document document)
        {
            if (windowClosed)
            {
                document.Dispose();
                return;
            }

            var tab = new EditorTab(document);
            tab.SelectButton = new Button
            {
                Width = DocumentSelectWidth, Height = 40, Padding = new Thickness(5, 0, 3, 0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("38,*"), ColumnSpacing = 6,
                    Children = { tab.Thumbnail, tab.Caption },
                },
            };
            Grid.SetColumn(tab.Caption, 1);
            tab.SelectButton.Classes.Add("workspaceAction");
            tab.SelectButton.Click += (_, _) => ActivateDocument(tab);
            tab.SelectButton.PointerReleased += async (_, e) =>
            {
                if (e.InitialPressMouseButton != MouseButton.Middle) return;
                e.Handled = true;
                await RequestTabCloseAsync(tab);
            };
            tab.CloseButton = new Button { Width = DocumentCloseWidth, Height = 40, Content = "×", FontSize = 17 };
            tab.CloseButton.Classes.Add("workspaceAction");
            tab.CloseButton.Click += async (_, _) => await RequestTabCloseAsync(tab);
            tab.Container = new Border
            {
                Height = 42, VerticalAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(0, 0, 0, 2),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Children = { tab.SelectButton, tab.CloseButton },
                },
            };
            tab.Container.Classes.Add("documentTab");
            documents.Add(tab);
            this.FindControl<StackPanel>("DocumentTabs").Children.Add(tab.Container);
            ActivateDocument(tab);
        }

        private void ActivateDocument(EditorTab tab)
        {
            if (activeTab == tab) return;
            EndInteractions();
            CommitLayerOpacity();
            if (activeTab != null)
            {
                activeTab.Viewport = view.Viewport;
                activeTab.Container.Classes.Remove("selected");
            }
            activeTab = tab;
            SetDocument(tab?.Document);
            RefreshOnionNeighbours();
            if (tab != null)
            {
                tab.Container.Classes.Add("selected");
                if (tab.Viewport is { } viewport) view.RestoreViewport(viewport);
            }
            LayoutDocumentTabs();
            view.Focus();
            SyncZoom();
        }

        private void OnDocumentTabStripSizeChanged(object sender, SizeChangedEventArgs e) => LayoutDocumentTabs();

        private void LayoutDocumentTabs()
        {
            var strip = this.FindControl<Grid>("DocumentTabStrip");
            if (strip.Bounds.Width <= 0) return;

            var tabsPanel = this.FindControl<StackPanel>("DocumentTabs");
            var overflowButton = this.FindControl<Button>("DocumentOverflow");
            double width = strip.Bounds.Width - tabsPanel.Margin.Left - tabsPanel.Margin.Right;
            double tabWithGap = DocumentSelectWidth + DocumentCloseWidth + tabsPanel.Spacing;
            bool hasOverflow = documents.Count * tabWithGap > width + tabsPanel.Spacing;
            overflowButton.Flyout?.Hide();
            overflowButton.IsVisible = hasOverflow;
            if (hasOverflow) width -= overflowButton.Width;

            int slots = Math.Max(1, (int)Math.Floor((width + tabsPanel.Spacing) / tabWithGap));
            int activeIndex = documents.IndexOf(activeTab);
            // Leave the first tabs in place and use the last available slot for the active tab.
            int leadingSlots = activeIndex >= slots ? slots - 1 : slots;
            double selectWidth = Math.Clamp(width - DocumentCloseWidth, 0, DocumentSelectWidth);
            for (int index = 0; index < documents.Count; index++)
            {
                var tab = documents[index];
                tab.Container.IsVisible = !hasOverflow || index < leadingSlots || tab == activeTab;
                tab.SelectButton.Width = selectWidth;
            }
            overflowButton.Flyout = hasOverflow ? new MenuFlyout
            {
                Placement = PlacementMode.BottomEdgeAlignedRight,
                ItemsSource = documents.Where(tab => !tab.Container.IsVisible).Select(CreateOverflowItem).ToArray(),
            } : null;
        }

        private MenuItem CreateOverflowItem(EditorTab tab)
        {
            var thumbnail = new Image { Width = 38, Height = 30 };
            thumbnail.Bind(Image.SourceProperty, new Binding(nameof(Image.Source)) { Source = tab.Thumbnail });
            var title = new Binding(nameof(TextBlock.Text)) { Source = tab.Caption };
            var header = new TextBlock();
            header.Bind(TextBlock.TextProperty, title);
            var item = new MenuItem { Header = header, Icon = thumbnail };
            item.Bind(AutomationProperties.NameProperty, new Binding(nameof(TextBlock.Text)) { Source = tab.Caption });
            item.Click += (_, _) =>
            {
                if (documents.Contains(tab)) ActivateDocument(tab);
            };
            return item;
        }

        private void RefreshDocumentTab(EditorTab tab)
        {
            if (tab == null) return;
            var document = tab.Document;
            string title = document.Name + (document.Dirty ? " *" : "");
            tab.Caption.Text = title;
            AutomationProperties.SetName(tab.SelectButton, title);
            ToolTip.SetTip(tab.SelectButton, title);
            string close = $"Close {document.Name}";
            AutomationProperties.SetName(tab.CloseButton, close);
            ToolTip.SetTip(tab.CloseButton, close);

            long revision = document.Hist[document.HI].Revision;
            if (revision == tab.ThumbnailRevision) return;
            var previous = tab.Thumbnail.Source as Bitmap;
            tab.Thumbnail.Source = CreateThumbnail(document.Composite(), 38, 30, checkerboard: true);
            tab.ThumbnailRevision = revision;
            previous?.Dispose();
        }

        private void CycleDocuments(int direction)
        {
            if (documents.Count < 2) return;
            int index = documents.IndexOf(activeTab);
            ActivateDocument(documents[(index + direction + documents.Count) % documents.Count]);
        }

        private void OnDocumentCycleKeyDown(object sender, KeyEventArgs e)
        {
            if (documents.Count < 2 || e.Key != Key.Tab) return;
            if (e.KeyModifiers == KeyModifiers.Control) CycleDocuments(1);
            else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)) CycleDocuments(-1);
            else return;
            e.Handled = true;
        }

        private void RemoveDocument(EditorTab tab)
        {
            int index = documents.IndexOf(tab);
            if (index < 0) return;
            documents.RemoveAt(index);
            if (tab == activeTab)
                ActivateDocument(documents.Count == 0 ? null : documents[Math.Min(index, documents.Count - 1)]);
            this.FindControl<StackPanel>("DocumentTabs").Children.Remove(tab.Container);
            LayoutDocumentTabs();
            tab.Dispose();
        }

        private async void OnCloseDocument(object sender, RoutedEventArgs e) => await RequestTabCloseAsync(activeTab);

        private async Task RequestTabCloseAsync(EditorTab tab)
        {
            if (tab == null || tabDialogOpen || !documents.Contains(tab)) return;
            if (tab == activeTab)
            {
                FinishCanvasDraft();
                EndInteractions();
                CommitLayerOpacity();
            }
            tabDialogOpen = true;
            try
            {
                if (CloseAnimationFrameDocument(tab.Document) || await ConfirmDocumentCloseAsync(tab))
                    RemoveDocument(tab);
            }
            catch (Exception error)
            {
                await Dialogs.Info(this, "Close image", error.Message);
            }
            finally
            {
                tabDialogOpen = false;
            }
        }

        private async Task<bool> ConfirmDocumentCloseAsync(EditorTab tab)
        {
            if (!tab.Document.Dirty) return true;
            var decision = await Dialogs.ConfirmSave(this, tab.Document.Name);
            if (decision == SaveDecision.Discard) return true;
            if (decision != SaveDecision.Save) return false;
            ActivateDocument(tab);
            return await SaveDocumentAsync(tab.Document, saveAs: false);
        }

        private async void OnEditorClosing(object sender, WindowClosingEventArgs e)
        {
            if (approvedWindowClose) return;
            if (tabDialogOpen)
            {
                e.Cancel = true;
                return;
            }
            FinishCanvasDraft();
            EndInteractions();
            CommitLayerOpacity();
            var dirtyTabs = documents.Where(tab => tab.Document.Dirty && !IsAnimationFrameDocument(tab.Document)).ToArray();
            var precision = precisionWindows.Where(window => window.NeedsOwnerCloseCheck).ToArray();
            if (dirtyTabs.Length == 0 && !HasUnsavedAnimationProject && precision.Length == 0) return;

            e.Cancel = true;
            tabDialogOpen = true;
            try
            {
                foreach (var window in precision)
                    if (precisionWindows.Contains(window) && !await window.ConfirmOwnerCloseAsync()) return;
                if (!await ConfirmAnimationTimelineCloseAsync()) return;
                foreach (var tab in dirtyTabs)
                {
                    ActivateDocument(tab);
                    if (!await ConfirmDocumentCloseAsync(tab)) return;
                }
                approvedWindowClose = true;
            }
            finally
            {
                tabDialogOpen = false;
            }
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            windowClosed = true;
            paperTexture?.Dispose();
            paperTexture = null;
            CloseAnimationTimeline();
            automation?.Dispose();
            CancelCanvasDraft();
            if (doc != null) doc.Changed -= OnDocumentChanged;
            view.Document = doc = null;
            view.DisposeSurface();
            foreach (var tab in documents) tab.Dispose();
            documents.Clear();
            base.OnClosed(e);
        }
    }
}
