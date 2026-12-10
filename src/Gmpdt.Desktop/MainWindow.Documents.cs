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

        // UI order is shared; every object in documents/activeTab remains a
        // real 8-bit document. Never insert a precision adapter in that list.
        private abstract class WorkspaceTab : IDisposable
        {
            public abstract string DisplayName { get; }
            public abstract bool Dirty { get; }
            public abstract Control PrimarySymbol { get; }
            public abstract Control CreateOverflowSymbol();
            public Border Container { get; set; }
            public TextBlock Caption { get; } = new()
            {
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            };
            public Button SelectButton { get; set; }
            public Button CloseButton { get; set; }
            public abstract void Dispose();
        }

        private sealed class EditorTab(Document document) : WorkspaceTab
        {
            public Document Document { get; } = document;
            public Image Thumbnail { get; } = new() { Width = 38, Height = 30 };
            public override string DisplayName => Document.Name;
            public override bool Dirty => Document.Dirty;
            public override Control PrimarySymbol => Thumbnail;
            public (double Zoom, double PanX, double PanY)? Viewport { get; set; }
            public long ThumbnailRevision { get; set; } = -1;

            public override Control CreateOverflowSymbol()
            {
                var thumbnail = new Image { Width = 38, Height = 30 };
                thumbnail.Bind(Image.SourceProperty, new Binding(nameof(Image.Source)) { Source = Thumbnail });
                return thumbnail;
            }

            public override void Dispose()
            {
                (Thumbnail.Source as Bitmap)?.Dispose();
                Thumbnail.Source = null;
                Document.Dispose();
            }
        }

        private readonly List<EditorTab> documents = new();
        private readonly List<WorkspaceTab> workspaceTabs = new();
        private WorkspaceTab activeWorkspaceTab;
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
            documents.Add(tab);
            AttachWorkspaceTab(tab);
        }

        private void AttachWorkspaceTab(WorkspaceTab tab)
        {
            tab.SelectButton = new Button
            {
                Width = DocumentSelectWidth, Height = 40, Padding = new Thickness(5, 0, 3, 0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("38,*"), ColumnSpacing = 6,
                    Children = { tab.PrimarySymbol, tab.Caption },
                },
            };
            Grid.SetColumn(tab.Caption, 1);
            tab.SelectButton.Classes.Add("workspaceAction");
            tab.SelectButton.Click += (_, _) => ActivateWorkspaceTab(tab);
            tab.SelectButton.PointerReleased += async (_, e) =>
            {
                if (e.InitialPressMouseButton != MouseButton.Middle) return;
                e.Handled = true;
                await RequestWorkspaceTabCloseAsync(tab);
            };
            tab.CloseButton = new Button { Width = DocumentCloseWidth, Height = 40, Content = "×", FontSize = 17 };
            tab.CloseButton.Classes.Add("workspaceAction");
            tab.CloseButton.Click += async (_, _) => await RequestWorkspaceTabCloseAsync(tab);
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
            workspaceTabs.Add(tab);
            this.FindControl<StackPanel>("DocumentTabs").Children.Add(tab.Container);
            RefreshWorkspaceTabCaption(tab);
            ActivateWorkspaceTab(tab);
        }

        private void ActivateDocument(EditorTab tab) => ActivateWorkspaceTab(tab);

        private void ActivateWorkspaceTab(WorkspaceTab tab)
        {
            if (activeWorkspaceTab == tab) return;
            ActivePrecisionPane?.FinishActiveStroke();
            EndInteractions();
            CommitLayerOpacity();
            if (activeTab != null)
            {
                activeTab.Viewport = view.Viewport;
                RefreshDocumentTab(activeTab);
            }
            activeWorkspaceTab?.Container.Classes.Remove("selected");
            activeWorkspaceTab = tab;
            activeTab = tab as EditorTab;

            // Clear the existing raster target before enabling precision input;
            // SetDocument also unhooks changes from the previous raster tab.
            SetDocument(activeTab?.Document);
            RefreshOnionNeighbours();
            if (tab != null) tab.Container.Classes.Add("selected");
            MountPrecisionWorkspace();
            SyncPsdImportNotice();
            if (activeTab?.Viewport is { } viewport) view.RestoreViewport(viewport);
            LayoutDocumentTabs();
            if (ActivePrecisionPane is { } pane) pane.Focus();
            else view.Focus();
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
            bool hasOverflow = workspaceTabs.Count * tabWithGap > width + tabsPanel.Spacing;
            overflowButton.Flyout?.Hide();
            overflowButton.IsVisible = hasOverflow;
            if (hasOverflow) width -= overflowButton.Width;

            int slots = Math.Max(1, (int)Math.Floor((width + tabsPanel.Spacing) / tabWithGap));
            int activeIndex = workspaceTabs.IndexOf(activeWorkspaceTab);
            // Leave the first tabs in place and use the last available slot for the active tab.
            int leadingSlots = activeIndex >= slots ? slots - 1 : slots;
            double selectWidth = Math.Clamp(width - DocumentCloseWidth, 0, DocumentSelectWidth);
            for (int index = 0; index < workspaceTabs.Count; index++)
            {
                var tab = workspaceTabs[index];
                tab.Container.IsVisible = !hasOverflow || index < leadingSlots || tab == activeWorkspaceTab;
                tab.SelectButton.Width = selectWidth;
            }
            overflowButton.Flyout = hasOverflow ? new MenuFlyout
            {
                Placement = PlacementMode.BottomEdgeAlignedRight,
                ItemsSource = workspaceTabs.Where(tab => !tab.Container.IsVisible).Select(CreateOverflowItem).ToArray(),
            } : null;
        }

        private MenuItem CreateOverflowItem(WorkspaceTab tab)
        {
            var title = new Binding(nameof(TextBlock.Text)) { Source = tab.Caption };
            var header = new TextBlock();
            header.Bind(TextBlock.TextProperty, title);
            var item = new MenuItem { Header = header, Icon = tab.CreateOverflowSymbol() };
            item.Bind(AutomationProperties.NameProperty, new Binding(nameof(TextBlock.Text)) { Source = tab.Caption });
            item.Click += (_, _) =>
            {
                if (workspaceTabs.Contains(tab)) ActivateWorkspaceTab(tab);
            };
            return item;
        }

        private void RefreshWorkspaceTabCaption(WorkspaceTab tab)
        {
            if (tab == null) return;
            string title = tab.DisplayName + (tab.Dirty ? " *" : "");
            tab.Caption.Text = title;
            AutomationProperties.SetName(tab.SelectButton, title);
            ToolTip.SetTip(tab.SelectButton, title);
            string close = $"Close {tab.DisplayName}";
            AutomationProperties.SetName(tab.CloseButton, close);
            ToolTip.SetTip(tab.CloseButton, close);
        }

        private void RefreshDocumentTab(EditorTab tab)
        {
            if (tab == null) return;
            var document = tab.Document;
            RefreshWorkspaceTabCaption(tab);
            long revision = document.Hist[document.HI].Revision;
            if (revision == tab.ThumbnailRevision) return;
            var previous = tab.Thumbnail.Source as Bitmap;
            tab.Thumbnail.Source = CreateThumbnail(document.Composite(), 38, 30, checkerboard: true);
            tab.ThumbnailRevision = revision;
            previous?.Dispose();
        }

        private void CycleDocuments(int direction)
        {
            if (workspaceTabs.Count < 2) return;
            int index = workspaceTabs.IndexOf(activeWorkspaceTab);
            ActivateWorkspaceTab(workspaceTabs[(index + direction + workspaceTabs.Count) % workspaceTabs.Count]);
        }

        private void OnDocumentCycleKeyDown(object sender, KeyEventArgs e)
        {
            if (workspaceTabs.Count < 2 || e.Key != Key.Tab) return;
            if (e.KeyModifiers == KeyModifiers.Control) CycleDocuments(1);
            else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)) CycleDocuments(-1);
            else return;
            e.Handled = true;
        }

        private void RemoveDocument(EditorTab tab)
        {
            if (!documents.Remove(tab)) return;
            RemoveWorkspaceTab(tab);
        }

        private void RemoveWorkspaceTab(WorkspaceTab tab)
        {
            int index = workspaceTabs.IndexOf(tab);
            if (index < 0) return;
            workspaceTabs.RemoveAt(index);
            if (tab == activeWorkspaceTab)
                ActivateWorkspaceTab(workspaceTabs.Count == 0 ? null : workspaceTabs[Math.Min(index, workspaceTabs.Count - 1)]);
            this.FindControl<StackPanel>("DocumentTabs").Children.Remove(tab.Container);
            LayoutDocumentTabs();
            tab.Dispose();
        }

        private async void OnCloseDocument(object sender, RoutedEventArgs e) =>
            await RequestWorkspaceTabCloseAsync(activeWorkspaceTab);

        private async Task RequestWorkspaceTabCloseAsync(WorkspaceTab tab)
        {
            if (tab == null || tabDialogOpen || !workspaceTabs.Contains(tab)) return;
            if (tab == activeTab)
            {
                FinishCanvasDraft();
                EndInteractions();
                CommitLayerOpacity();
            }
            tabDialogOpen = true;
            try
            {
                if (tab is PrecisionTab precision)
                {
                    precision.Pane.FinishActiveStroke();
                    if (await precision.Pane.ConfirmOwnerCloseAsync()) RemoveWorkspaceTab(precision);
                }
                else if (tab is EditorTab editor &&
                    (CloseAnimationFrameDocument(editor.Document) || await ConfirmDocumentCloseAsync(editor)))
                    RemoveDocument(editor);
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

        private bool PrepareEditorClose()
        {
            FinishCanvasDraft();
            EndInteractions();
            CommitLayerOpacity();
            ActivePrecisionPane?.FinishActiveStroke();
            return documents.Any(tab => tab.Document.Dirty && !IsAnimationFrameDocument(tab.Document)) ||
                HasUnsavedAnimationProject ||
                workspaceTabs.OfType<PrecisionTab>().Any(tab => tab.Pane.NeedsOwnerCloseCheck) ||
                precisionWindows.Any(window => window.NeedsOwnerCloseCheck);
        }

        // Used by both an ordinary window close and an explicitly requested update.
        // Never hand off installation before the editor has accepted its normal save/discard flow.
        private async Task<bool> ConfirmEditorCloseAsync()
        {
            if (tabDialogOpen) return false;
            tabDialogOpen = true;
            try
            {
                foreach (var window in precisionWindows.Where(window => window.NeedsOwnerCloseCheck).ToArray())
                    if (precisionWindows.Contains(window) && !await window.ConfirmOwnerCloseAsync()) return false;
                foreach (var tab in workspaceTabs.OfType<PrecisionTab>().Where(tab => tab.Pane.NeedsOwnerCloseCheck).ToArray())
                {
                    ActivateWorkspaceTab(tab);
                    if (!await tab.Pane.ConfirmOwnerCloseAsync()) return false;
                }
                if (!await ConfirmAnimationTimelineCloseAsync()) return false;
                foreach (var tab in documents.Where(tab => tab.Document.Dirty && !IsAnimationFrameDocument(tab.Document)).ToArray())
                {
                    ActivateDocument(tab);
                    if (!await ConfirmDocumentCloseAsync(tab)) return false;
                }
                return true;
            }
            finally
            {
                tabDialogOpen = false;
            }
        }

        private async void OnEditorClosing(object sender, WindowClosingEventArgs e)
        {
            if (approvedWindowClose) return;
            if (tabDialogOpen)
            {
                e.Cancel = true;
                return;
            }
            if (!PrepareEditorClose()) return;
            e.Cancel = true;
            if (!await ConfirmEditorCloseAsync()) return;
            approvedWindowClose = true;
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
            if (this.FindControl<ContentControl>("PrecisionTabHost") is { } host) host.Content = null;
            foreach (var tab in workspaceTabs) tab.Dispose();
            workspaceTabs.Clear();
            documents.Clear();
            activeWorkspaceTab = null;
            activeTab = null;
            base.OnClosed(e);
            SignalReadyForPortableUpdate();
        }
    }
}
