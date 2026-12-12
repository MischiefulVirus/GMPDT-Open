// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SD = System.Drawing;
using SColor = System.Drawing.Color;

namespace PaintClone
{
    internal enum PaintTool { Brush, Eraser, Pencil, PaintBucket, ColorPicker, RectSelect, EllipseSelect, LassoSelect, MagicWand, MoveSelectedPixels, MoveSelection, Gradient, Line, Rectangle, Ellipse, RoundedRectangle, Zoom, Pan, PickLayer, EraserBucket, Smudge, BlurBrush, LiquifyPush, LassoFill, LassoEraser, SelectionBrush, CloneStamp, Text,
        FreeformShape, Triangle, Diamond, Pentagon, Hexagon, Star, Octagon, Arrow, Cross,
        Trapezoid, Parallelogram, RightTriangle, Heptagon, ThreePointStar, FourPointStar, SixPointStar,
        NotchedArrow, PentagonArrow, ChevronArrow, RectangularCallout, RoundedCallout, EllipseCallout,
        CloudCallout, LightningBolt, CheckMark, Multiply, Gear, Heart, Recolor, RulerAnchor }

    public sealed partial class MainWindow : Window
    {
        private static readonly PaintTool[] ToolValues = Enum.GetValues<PaintTool>();

        private static readonly string[] ToolNames = new[]
        {
            "Paintbrush", "Eraser", "Pencil", "Paint Bucket",
            "Color Picker", "Rectangle Select", "Ellipse Select", "Lasso Select", "Magic Wand",
            "Move Selected Pixels", "Move Selection",
            "Gradient", "Line", "Rectangle", "Ellipse", "Rounded Rectangle",
            "Zoom", "Pan", "Pick Layer", "Eraser Bucket",
            "Smudge Brush", "Blur Brush", "Liquify Push", "Lasso Fill",
            "Lasso Eraser", "Selection Brush", "Clone Stamp", "Text",
        }.Concat(OriginalShapeGeometry.Names.Skip(4)).Concat(new[] { "Recolor", "Ruler Anchor" }).ToArray();

        private static readonly PaintTool[] SelectionTools =
        {
            PaintTool.RectSelect, PaintTool.EllipseSelect, PaintTool.LassoSelect, PaintTool.MagicWand,
        };

        private static readonly PaintTool[] MoveTools =
        {
            PaintTool.MoveSelectedPixels, PaintTool.MoveSelection,
        };

        private readonly DocumentView view;
        private AutomationServer automation;
        private Document doc;
        private PaintTool tool = PaintTool.Brush;
        private SColor primary = SColor.Black;
        private SColor secondary = SColor.White;
        private double brushSize = 4;
        private double opacity = 1;
        private bool syncing;
        private float? layerOpacityBeforeEdit;

        private bool painting;
        private SD.Graphics strokeGraphics;
        private SD.PointF lastPaint;
        private SD.PointF brushFiltered;
        private SColor strokeColor = SColor.Black;
        private int[] strokeOriginal;
        private byte[] strokeSelection;
        private Document strokeDocument;
        private Layer strokeLayer;
        private SD.Bitmap strokeBitmap;
        private BrushPresetRaster brushRaster;
        private BrushDwellTimer brushDwell;
        private long brushRateTime;
        private SD.PointF brushRatePoint;
        private float brushRate;
        private DrawingRulerStroke strokeRuler;
        private BrushPresetRaster[] rulerBrushRasters;
        private SD.PointF[] eraserPassPoints;
        private double brushHardness = 75;

        private bool panning;
        private Point panStart;
        private double panOriginX, panOriginY;

        private bool selecting;
        private SD.PointF selectionStart;
        private SelMode selectionMode = SelMode.Replace;
        private List<SD.PointF> lassoPoints;
        private bool spaceDown;

        public MainWindow() : this(CanvasSurroundPreference.StartupPath) { }

        internal MainWindow(string canvasSurroundPreferencePath)
        {
            InitializeComponent();
            InitializeEditorTheme();
            InitializeColorStudio();
            view = this.FindControl<DocumentView>("View");
            InitializeCanvasSurround(canvasSurroundPreferencePath);
            InitializeSoloLayerView();
            InitializeDraftLayers();
            view.RenderRulerGuide = DrawRulerGuide;
            InitializeDrawingGuides();
            InitializeStudioImageViews();
            view.RenderWarpGuide = DrawWarpGuide;
            view.RenderComicGuides = DrawComicGuides;
            view.RenderPaperPreview = DrawPaperPreview;
            InitializeBrushPane();
            InitializePenPressure();
            InitializeTextTool();
            InitializeOptionPreviews();
            InitializeWorkspace();
            InitializeHighDepthPngTool();

            PopulateEffectMenus();
            InitializeEffectDiscovery();
            InitializeCustomPixelFilterMenu();
            SyncPluginEffectMenu();
            PluginsRefreshed += () =>
            {
                SyncPluginEffectMenu();
                foreach (var tab in documents) tab.Document.InvalidateComposite();
                view.Refresh();
            };
            var repeatMenu = this.FindControl<MenuItem>("RepeatEffectMenu");
            SyncRepeatEffectMenu(repeatMenu);
            RepeatEffectStateChanged += () => SyncRepeatEffectMenu(repeatMenu);
            UpdateSwatches();
            UpdateBrushSize();

            view.PointerPressed += OnViewPointerPressed;
            view.PointerMoved += OnViewPointerMoved;
            view.PointerReleased += OnViewPointerReleased;
            view.PointerWheelChanged += OnViewWheel;
            Closed += (_, _) =>
            {
                brushDwell?.Stop();
                StopQuickShapeHold();
            };
            InitializeLayerMasks();
            view.RenderVectorInkPreview = DrawVectorInkPreview;
            InitializeCompactInkLayers();
            view.PointerCaptureLost += (_, capture) =>
            {
                if (ReferenceEquals(brushSizeDragPointer, capture.Pointer))
                {
                    brushSizeDragPointer = null;
                    return;
                }
                if (penStrokePointer != null && capture.Pointer != penStrokePointer ||
                    allLayerErasePointer != null && capture.Pointer != allLayerErasePointer) return;
                CancelVectorInk(capture.Pointer);
                CancelAreaPainting(capture.Pointer);
                ReleaseTextPointerCapture();
                if (gradient != null) gradient.Pointer = null;
                if (placement != null) placement.Pointer = null;
                if (selectionTransform != null) selectionTransform.Pointer = null;
                ReleaseShape();
                EndInteractions();
            };
            view.SizeChanged += (_, _) =>
            {
                if (placement != null) RefreshPlacementPreview();
                else if (selectionTransform != null) RefreshSelectionTransformPreview();
                else if (HasTextDraft) RefreshTextDraft();
                else if (HasWarp) RefreshWarpPreview();
                else CancelCanvasDraft();
            };

            var layerOpacity = this.FindControl<Slider>("LayerOpacity");
            layerOpacity.AddHandler(PointerReleasedEvent, (_, _) => CommitLayerOpacity(), RoutingStrategies.Bubble, handledEventsToo: true);
            layerOpacity.PointerCaptureLost += (_, _) => CommitLayerOpacity();
            layerOpacity.LostFocus += (_, _) => CommitLayerOpacity();
            layerOpacity.AddHandler(KeyUpEvent, (_, e) =>
            {
                if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
                    CommitLayerOpacity();
            }, RoutingStrategies.Bubble, handledEventsToo: true);

            InitializeCustomShortcuts();
            AddHandler(KeyDownEvent, OnDocumentCycleKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            KeyDown += OnWindowKeyDown;
            KeyUp += OnWindowKeyUp;
            Opened += (_, _) =>
            {
                view.Fit(shrinkOnly: true);
                view.Focus();
                UpdateStatus();
            };
            Deactivated += (_, _) =>
            {
                if (allLayerErase != null) FinishStroke();
                CancelAreaPainting();
            };
            Closing += OnEditorClosing;
            InitializeRecovery();
            InitializeUpdateUi();
            InitializeCommandMenuIcons();
            Opened += (_, _) => NotifyPortableUpdateOutcome();

            AddDocument(new Document(800, 600, true));
        }

        // ------------------------------------------------------------ setup
        private void PopulateEffectMenus()
        {
            var adjust = this.FindControl<MenuItem>("AdjustMenu");
            var effects = this.FindControl<MenuItem>("EffectsMenu");
            foreach (var effect in Fx.Adjust)
                adjust.Items.Add(EffectItem(effect));

            // Match the WinForms menu: sorted root categories, registration order within them.
            foreach (var section in Fx.Effects.GroupBy(effect => effect.Cat.Split('/')[0]).OrderBy(group => group.Key))
            {
                var category = new MenuItem { Header = section.Key, Icon = OriginalMenuIcon(EditorIcons.ForCategory(section.Key)) };
                foreach (var group in section.GroupBy(effect => effect.Cat))
                {
                    int slash = group.Key.IndexOf('/');
                    var parent = category;
                    if (slash >= 0)
                    {
                        string name = group.Key[(slash + 1)..];
                        parent = new MenuItem { Header = name, Icon = OriginalMenuIcon(EditorIcons.ForCategory(name)) };
                        category.Items.Add(parent);
                    }
                    foreach (var effect in group)
                        parent.Items.Add(EffectItem(effect));
                }
                effects.Items.Add(category);
            }
        }

        private MenuItem EffectItem(Effect effect)
        {
            var item = new MenuItem { Header = effect.Name, Icon = OriginalMenuIcon(EditorIcons.ForEffect(effect.Name)) };
            item.Click += async (_, _) => await ApplyEffect(effect);
            return item;
        }

        private void SetDocument(Document document)
        {
            EndBrushSizeDrag();
            CancelVectorInk();
            if (allLayerErase != null) FinishStroke();
            EndMaskStroke(false);
            CancelDrawingGuidePlacement();
            CancelCanvasDraft();
            CancelSelectionGesture();
            if (doc != null) doc.Changed -= OnDocumentChanged;
            doc = document;
            if (doc != null) doc.Changed += OnDocumentChanged;
            view.Document = doc;
            view.SelectionPreview = null;
            view.SelectionPolygon = null;
            view.DisposeSurface();
            view.Fit(shrinkOnly: true);
            this.FindControl<TextBlock>("EmptyDocumentStrip").IsVisible = doc == null;
            this.FindControl<TextBlock>("StatusPosition").Text = "";
            View.Refresh();
            RebuildLayerList();
            SyncHistory();
            SyncLayerControls();
            UpdateTitle();
            UpdateStatus();
        }

        private void OnDocumentChanged()
        {
            CancelVectorInk();
            EndMaskStroke(false);
            CancelCanvasDraft();
            CancelSelectionGesture();
            // Changes from Commit/Restore already invalidate the full canvas or register a region.
            View.RefreshFromDocument();
            RebuildLayerList();
            SyncHistory();
            SyncLayerControls();
            UpdateTitle();
            UpdateStatus();
        }

        private void RebuildLayerList()
        {
            syncing = true;
            var list = this.FindControl<ListBox>("LayerList");
            var rows = doc?.Layers.AsEnumerable().Reverse().Select(CreateLayerRow).ToArray();
            list.ItemsSource = rows;
            SelectLayerRows(list, rows);
            syncing = false;
        }

        private void SyncLayerControls()
        {
            SyncFloodOptions();
            this.FindControl<StackPanel>("LayerControls").IsEnabled = doc != null;
            this.FindControl<Button>("LayerPropertiesAction").IsEnabled = doc != null;
            layerOpacityBeforeEdit = null;
            if (doc == null) return;
            syncing = true;
            var layer = doc.Active;
            this.FindControl<Slider>("LayerOpacity").Value = layer.Opacity * 100;
            this.FindControl<ComboBox>("BlendBox").SelectedIndex = (int)layer.Blend;
            this.FindControl<CheckBox>("LayerVisible").IsChecked = layer.Visible;
            syncing = false;
        }

        private void UpdateTitle()
        {
            if (ActivePrecisionPane != null) { RefreshPrecisionChrome(); return; }
            Title = doc == null ? "GMPDT" : $"{doc.Name}{(doc.Dirty ? "*" : "")} - GMPDT";
            RefreshDocumentTab(activeTab);
        }

        private void UpdateStatus()
        {
            if (ActivePrecisionPane != null) { RefreshPrecisionChrome(); return; }
            SyncLayerMaskMenu();
            this.FindControl<TextBlock>("StatusLeft").Text = doc == null ? "" : ToolNames[(int)tool] +
                (EditingLayerMask ? " · Editing mask (black hides, white reveals)" : "");
            SyncVectorInkControls();
            this.FindControl<TextBlock>("StatusLeft").Text += VectorInkStatus();
            var selection = doc?.HasSel == true ? doc.SelBounds() : default;
            this.FindControl<TextBlock>("StatusSelection").Text = doc?.HasSel == true ? $"Selection: {selection.Width} × {selection.Height}" : "";
            this.FindControl<TextBlock>("StatusSize").Text = doc == null ? "" : $"{doc.W} × {doc.H}";
            SyncZoom();
        }

        private void UpdateCursorStatus(Point p)
        {
            if (doc == null) return;
            var image = view.ToImage(p);
            this.FindControl<TextBlock>("StatusPosition").Text = image is { } pt ? $"{(int)pt.X}, {(int)pt.Y}" : "";
        }

        private void UpdateSwatches()
        {
            this.FindControl<Button>("PrimarySwatch").Background = ToBrush(primary);
            this.FindControl<Button>("SecondarySwatch").Background = ToBrush(secondary);
            this.FindControl<TextBox>("PrimaryHex").Text = $"#{primary.R:X2}{primary.G:X2}{primary.B:X2}";
            RecordStudioColor();
            RefreshGradientPreview();
            RefreshShapePreview();
            RefreshTextDraft();
        }

        private static IBrush ToBrush(SColor color) =>
            new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));

        private void UpdateBrushSize()
        {
            view.BrushRadius = brushSize / 2;
            view.RefreshCursor();
        }

        // ------------------------------------------------------------ tools and colors
        private void OnToolChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncing) return;
            if (this.FindControl<ListBox>("ToolBox").SelectedItem is not ListBoxItem { Tag: int index }) return;
            ActivateWorkspaceTool(index);
        }

        private void ActivateWorkspaceTool(int index)
        {
            if (tool != ToolValues[index])
            {
                EndBrushSizeDrag();
                CancelVectorInk();
                if (allLayerErase != null) FinishStroke();
                CancelAreaPainting();
                FinishRetouch();
                FinishRecolor();
                FinishCloneStamp();
                CancelSelectionGesture();
                FinishCanvasDraft();
            }
            tool = ToolValues[index];
            this.FindControl<TextBlock>("CurrentTool").Text = ToolNames[index];
            this.FindControl<Image>("CurrentToolIcon").Source = workspaceIcons[ToolNames[index]];
            bool hasAntialias = HasWidthOptions || tool is PaintTool.LassoFill or PaintTool.LassoEraser;
            this.FindControl<StackPanel>("BrushOptions").IsVisible = hasAntialias;
            this.FindControl<TextBlock>("BrushWidthLabel").IsVisible = HasWidthOptions;
            this.FindControl<NumericUpDown>("BrushSize").IsVisible = HasWidthOptions;
            this.FindControl<Button>("BrushSizeDecrease").IsVisible = HasWidthOptions;
            this.FindControl<Button>("BrushSizeIncrease").IsVisible = HasWidthOptions;
            this.FindControl<CheckBox>("CloneStampHeal").IsVisible = tool == PaintTool.CloneStamp;
            this.FindControl<StackPanel>("RetouchOptions").IsVisible = IsRetouchTool;
            this.FindControl<ComboBox>("LiquifyMode").IsVisible = tool == PaintTool.LiquifyPush;
            UpdateTextToolVisibility();
            SetRecolorOptionsVisible(tool == PaintTool.Recolor);
            view.CloneSource = tool == PaintTool.CloneStamp ? CloneStampSource : null;
            view.Cursor = tool == PaintTool.Text ? new Cursor(StandardCursorType.Ibeam) : null;
            this.FindControl<ToggleButton>("BrushSmoothing").IsVisible = tool == PaintTool.Brush;
            SyncVectorInkControls();
            this.FindControl<StackPanel>("GradientOptions").IsVisible = tool == PaintTool.Gradient;
            this.FindControl<StackPanel>("LineOptions").IsVisible = IsShapeTool;
            this.FindControl<ComboBox>("LineMode").IsVisible = tool == PaintTool.Line;
            this.FindControl<ToggleButton>("QuickShapeToggle").IsVisible = tool == PaintTool.FreeformShape;
            this.FindControl<ComboBox>("ShapeFill").IsVisible = IsShapeTool && tool != PaintTool.Line;
            if (IsShapeTool) this.FindControl<ComboBox>("ShapePreset").SelectedIndex = Array.IndexOf(ShapeTools, tool);
            SyncCanvasEditActions();
            this.FindControl<StackPanel>("PaintOpacityOptions").IsVisible = tool is PaintTool.Brush or PaintTool.Pencil or PaintTool.PaintBucket;
            this.FindControl<StackPanel>("ToleranceOptions").IsVisible = tool is PaintTool.MagicWand or PaintTool.PaintBucket or PaintTool.EraserBucket or PaintTool.Recolor;
            this.FindControl<StackPanel>("SelectionModeOptions").IsVisible = IsSelectionTool;
            UpdateFloodOptionsForTool();
            var brushPane = this.FindControl<Control>("BrushPane");
            if (brushPane != null) brushPane.IsVisible = tool is PaintTool.Brush or PaintTool.Recolor;
            view.ShowBrushCursor = IsRetouchTool || tool is PaintTool.Brush or PaintTool.Eraser or PaintTool.Pencil or PaintTool.PaintBucket or PaintTool.SelectionBrush or PaintTool.CloneStamp or PaintTool.Recolor;
            view.RefreshCursor();
            UpdateStatus();
            if (IsVisible) view.Focus();
        }

        private bool IsRetouchTool => tool is PaintTool.Smudge or PaintTool.BlurBrush or PaintTool.LiquifyPush;
        private bool HasWidthOptions => IsShapeTool || IsRetouchTool || tool is PaintTool.Brush or PaintTool.Eraser or PaintTool.SelectionBrush or PaintTool.CloneStamp or PaintTool.Recolor;

        private bool IsSelectionTool => tool is PaintTool.RectSelect or PaintTool.EllipseSelect or PaintTool.LassoSelect or PaintTool.MagicWand;

        private int FloodTolerance =>
            this.FindControl<NumericUpDown>("Tolerance")?.Value is decimal value
                ? (int)Math.Clamp(value, 0m, 100m)
                : 50;

        private bool FloodContiguous => this.FindControl<ComboBox>("ContiguousMode")?.SelectedIndex != 1;

        private bool SampleImage => this.FindControl<ComboBox>("SamplingMode")?.SelectedIndex == 1;

        private SelMode SelectionOption
        {
            get
            {
                int index = this.FindControl<ComboBox>("SelectionMode")?.SelectedIndex ?? 0;
                return (SelMode)Math.Clamp(index, 0, 4);
            }
        }

        private void OnSizeChanged(object sender, NumericUpDownValueChangedEventArgs e)
        {
            if (e.NewValue is decimal size)
            {
                brushSize = (double)size;
                if (view != null) UpdateBrushSize();
                RefreshShapePreview();
            }
        }

        private void ChangeBrushSize(decimal delta)
        {
            var size = this.FindControl<NumericUpDown>("BrushSize");
            size.Value = Math.Clamp((decimal)brushSize + delta, size.Minimum, size.Maximum);
            view.Focus();
        }

        private void OnDecreaseBrushSize(object sender, Avalonia.Interactivity.RoutedEventArgs e) => ChangeBrushSize(-1);

        private void OnIncreaseBrushSize(object sender, Avalonia.Interactivity.RoutedEventArgs e) => ChangeBrushSize(1);

        private void OnBrushAntialiasClick(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            RefreshShapePreview();
            RefreshTextDraft();
            view.Focus();
        }

        private void OnBrushSmoothingClick(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            UpdateBrushDetails();
            view.Focus();
        }

        private void OnOpacityChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            opacity = Math.Clamp(e.NewValue / 100.0, 0.01, 1);
            this.FindControl<TextBlock>("OpacityLabel").Text = $"{(int)e.NewValue}%";
        }

        private void OnBrushPresetSelected(BrushPreset preset)
        {
            if (tool != PaintTool.Brush) return;
            if (preset.DefaultHardness >= 0) brushHardness = preset.DefaultHardness;
            if (preset.DefaultSize >= 0.25f)
            {
                var size = this.FindControl<NumericUpDown>("BrushSize");
                if (size != null)
                    size.Value = (decimal)Math.Clamp(preset.DefaultSize, (double)size.Minimum, (double)size.Maximum);
            }
            view.RefreshCursor();
        }

        private async void OnPickPrimary(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            var chosen = await Dialogs.ColorPicker(this, primary, "Primary Color");
            if (chosen is { } color) { primary = color; UpdateSwatches(); }
        }

        private async void OnPickSecondary(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            var chosen = await Dialogs.ColorPicker(this, secondary, "Secondary Color");
            if (chosen is { } color) { secondary = color; UpdateSwatches(); }
        }

        private void OnSwapColors(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            (primary, secondary) = (secondary, primary);
            UpdateSwatches();
        }

        // ------------------------------------------------------------ pointer input
        private void OnViewPointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (doc == null || penStrokePointer != null || allLayerErasePointer != null || vectorInkDraft != null || brushSizeDragPointer != null) return;
            var point = e.GetPosition(view);
            var properties = e.GetCurrentPoint(view).Properties;
            if (properties.IsMiddleButtonPressed || (spaceDown && properties.IsLeftButtonPressed) || tool == PaintTool.Pan)
            {
                if (placement == null && selectionTransform == null && !HasTextDraft && !HasWarp) CancelCanvasDraft();
                panning = true;
                panStart = point;
                panOriginX = view.PanX;
                panOriginY = view.PanY;
                e.Handled = true;
                return;
            }
            if (placement != null && (properties.IsLeftButtonPressed || properties.IsRightButtonPressed))
            {
                view.Focus();
                e.Handled = true;
                BeginPlacementDrag(e, view.ToImageUnclamped(point));
                return;
            }
            if (selectionTransform != null && (properties.IsLeftButtonPressed || properties.IsRightButtonPressed))
            {
                view.Focus();
                if (BeginSelectionTransformDrag(e, view.ToImageUnclamped(point), properties.IsRightButtonPressed))
                {
                    e.Handled = true;
                    return;
                }
            }
            if (HasTextDraft && HandleTextPointerPressed(e))
            {
                e.Handled = true;
                return;
            }
            if (TryBeginBrushModifier(e, point, properties.PointerUpdateKind))
            {
                e.Handled = true;
                return;
            }
            bool selectionTool = tool is PaintTool.RectSelect or PaintTool.EllipseSelect or PaintTool.LassoSelect or PaintTool.MagicWand;
            bool rightEdit = (tool == PaintTool.Gradient || IsShapeTool || selectionTool || IsMoveTool || IsAreaPaintingTool || IsRetouchTool || tool is PaintTool.PickLayer or PaintTool.EraserBucket or PaintTool.CloneStamp or PaintTool.Text or PaintTool.Recolor or PaintTool.RulerAnchor) &&
                properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
            bool pencilRight = tool == PaintTool.Pencil &&
                properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
            bool zoomClick = tool == PaintTool.Zoom && (properties.IsLeftButtonPressed || properties.IsRightButtonPressed);
            if (!properties.IsLeftButtonPressed && !rightEdit && !zoomClick && !pencilRight) return;
            var image = view.ToImage(point);
            if (image is not { } at)
            {
                FinishShape();
                return;
            }
            view.Focus();
            e.Handled = true;

            if (IsShapeTool)
            {
                BeginShape(e, at, rightEdit);
                return;
            }
            if (BeginVectorInk(e, at)) return;
            switch (tool)
            {
                case PaintTool.Gradient:
                    BeginGradient(e, at, rightEdit);
                    break;
                case PaintTool.MoveSelectedPixels:
                    StartSelectionTransform(e, at, rightEdit, pixels: true);
                    break;
                case PaintTool.MoveSelection:
                    StartSelectionTransform(e, at, rightEdit, pixels: false);
                    break;
                case PaintTool.Brush:
                    if (e.Pointer.Type == PointerType.Pen && !painting)
                    {
                        penStrokePointer = e.Pointer;
                        penRawPressure = properties.Pressure;
                    }
                    if (!painting)
                    {
                        BeginStroke(at);
                        if (penStrokePointer != null)
                        {
                            e.PreventGestureRecognition();
                            e.Pointer.Capture(view);
                        }
                    }
                    break;
                case PaintTool.Eraser:
                    if (ThroughLayerErasing)
                    {
                        allLayerErasePointer = e.Pointer;
                        e.PreventGestureRecognition();
                        e.Pointer.Capture(view);
                    }
                    BeginStroke(at);
                    break;
                case PaintTool.Pencil:
                    BeginStroke(at, pencilRight);
                    break;
                case PaintTool.PaintBucket:
                    FloodFill(at);
                    break;
                case PaintTool.LassoFill:
                case PaintTool.LassoEraser:
                case PaintTool.SelectionBrush:
                    BeginAreaPainting(e, at);
                    break;
                case PaintTool.Smudge:
                case PaintTool.BlurBrush:
                case PaintTool.LiquifyPush:
                    BeginRetouch(e, at, tool == PaintTool.Smudge ? 0 : tool == PaintTool.BlurBrush ? 1 : 2);
                    break;
                case PaintTool.Recolor:
                    BeginRecolor(e, at);
                    break;
                case PaintTool.RulerAnchor:
                    SetDrawingRulerAnchor(at);
                    break;
                case PaintTool.CloneStamp:
                    BeginCloneStamp(at, e.KeyModifiers.HasFlag(KeyModifiers.Control));
                    view.CloneSource = CloneStampSource;
                    view.RefreshCursor();
                    break;
                case PaintTool.Text:
                    BeginTextDraft(at, properties.IsRightButtonPressed);
                    break;
                case PaintTool.PickLayer:
                    PickLayerAt(at);
                    break;
                case PaintTool.EraserBucket:
                    EraseFloodAt(at);
                    break;
                case PaintTool.ColorPicker:
                    SampleColor(at);
                    break;
                case PaintTool.Zoom:
                    view.ZoomAt(point, properties.IsRightButtonPressed ? 0.8 : 1.25);
                    view.RefreshCursor();
                    UpdateStatus();
                    break;
                case PaintTool.RectSelect:
                case PaintTool.EllipseSelect:
                case PaintTool.LassoSelect:
                    BeginSelection(at, rightEdit, e.KeyModifiers);
                    break;
                case PaintTool.MagicWand:
                    ApplyWand(at, e.KeyModifiers);
                    break;
            }
        }

        private void OnViewPointerMoved(object sender, PointerEventArgs e)
        {
            var point = e.GetPosition(view);
            view.TrackPointer(point, view.ImageRect.Contains(point));
            UpdateCursorStatus(point);
            if (doc == null) return;
            if (brushSizeDragPointer != null)
            {
                if (ReferenceEquals(brushSizeDragPointer, e.Pointer))
                    MoveBrushSizeDrag(point);
                e.Handled = true;
                return;
            }
            if (MoveVectorInk(e.Pointer, point) || MoveTextPointer(e) || MoveAreaPainting(e) || MoveRetouch(e, view.ToImageUnclamped(point)) || MoveRecolor(e, view.ToImageUnclamped(point)))
            {
                e.Handled = true;
                return;
            }
            var buttons = e.GetCurrentPoint(view).Properties;
            if (CloneStampActive && (buttons.IsLeftButtonPressed || buttons.IsRightButtonPressed))
            {
                MoveCloneStamp(view.ToImageUnclamped(point));
                e.Handled = true;
                return;
            }
            if (placement != null && placement.Pointer == e.Pointer)
            {
                MovePlacement(point, e.KeyModifiers);
                e.Handled = true;
                return;
            }
            if (shapeDraft?.Pointer == e.Pointer)
            {
                MoveShape(point, e.KeyModifiers);
                e.Handled = true;
                return;
            }
            if (gradient?.Pointer == e.Pointer)
            {
                MoveGradient(point, e.KeyModifiers);
                e.Handled = true;
                return;
            }
            if (selectionTransform?.Pointer == e.Pointer)
            {
                MoveSelectionTransform(point, e.KeyModifiers);
                e.Handled = true;
                return;
            }
            if (panning)
            {
                view.PanX = panOriginX + (point.X - panStart.X);
                view.PanY = panOriginY + (point.Y - panStart.Y);
                if (selectionTransform != null) RefreshSelectionTransformPreview();
                else if (placement != null) RefreshPlacementPreview();
                else if (HasTextDraft) RefreshTextDraft();
                else if (HasWarp) RefreshWarpPreview();
                e.Handled = true;
                return;
            }
            if (painting)
            {
                if (allLayerErasePointer != null && e.Pointer != allLayerErasePointer) return;
                if (penStrokePointer != null)
                {
                    if (e.Pointer != penStrokePointer) return;
                    PaintPenSamples(e);
                }
                else PaintTo(view.ToImageUnclamped(point));
                e.Handled = true;
                return;
            }
            if (selecting)
            {
                var current = view.ToImageUnclamped(point);
                if (tool == PaintTool.LassoSelect)
                {
                    lassoPoints ??= new List<SD.PointF>();
                    if (lassoPoints.Count == 0 || lassoPoints[^1] != current) lassoPoints.Add(current);
                    view.SelectionPolygon = lassoPoints.ToArray();
                }
                else
                {
                    double x0 = Math.Clamp(Math.Min(selectionStart.X, current.X), 0, doc.W);
                    double y0 = Math.Clamp(Math.Min(selectionStart.Y, current.Y), 0, doc.H);
                    double x1 = Math.Clamp(Math.Max(selectionStart.X, current.X), 0, doc.W);
                    double y1 = Math.Clamp(Math.Max(selectionStart.Y, current.Y), 0, doc.H);
                    view.SelectionPreview = (new Rect(x0, y0, x1 - x0, y1 - y0), tool == PaintTool.EllipseSelect);
                }
                e.Handled = true;
            }
        }

        private void OnViewPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (brushSizeDragPointer != null)
            {
                if (ReferenceEquals(brushSizeDragPointer, e.Pointer) &&
                    e.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonReleased)
                {
                    MoveBrushSizeDrag(e.GetPosition(view));
                    EndBrushSizeDrag();
                }
                e.Handled = true;
                return;
            }
            if (FinishVectorInk(e)) { e.Handled = true; return; }
            var strokePointer = penStrokePointer ?? allLayerErasePointer;
            if (strokePointer != null &&
                (e.Pointer != strokePointer || e.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased))
                return;
            if (ReleaseTextPointer(e) || ReleaseAreaPainting(e) || ReleaseRetouch(e, view.ToImageUnclamped(e.GetPosition(view))) || ReleaseRecolor(e, view.ToImageUnclamped(e.GetPosition(view))))
            {
                e.Handled = true;
                return;
            }
            if (EndPlacementDrag(e))
            {
                e.Handled = true;
                return;
            }
            if (shapeDraft?.Pointer == e.Pointer && shapeDraft.ReleaseButton == e.GetCurrentPoint(view).Properties.PointerUpdateKind)
            {
                MoveShape(e.GetPosition(view), e.KeyModifiers);
                ReleaseShape();
                e.Pointer.Capture(null);
                e.Handled = true;
                return;
            }
            if (gradient?.Pointer == e.Pointer && gradient.ReleaseButton == e.GetCurrentPoint(view).Properties.PointerUpdateKind)
            {
                MoveGradient(e.GetPosition(view), e.KeyModifiers);
                gradient.Pointer = null;
                e.Pointer.Capture(null);
                e.Handled = true;
                return;
            }
            if (selectionTransform?.Pointer == e.Pointer &&
                selectionTransform.ReleaseButton == e.GetCurrentPoint(view).Properties.PointerUpdateKind)
            {
                MoveSelectionTransform(e.GetPosition(view), e.KeyModifiers);
                selectionTransform.Pointer = null;
                e.Pointer.Capture(null);
                e.Handled = true;
                return;
            }
            if (selecting && tool == PaintTool.LassoSelect)
            {
                var final = view.ToImageUnclamped(e.GetPosition(view));
                lassoPoints ??= new List<SD.PointF>();
                if (lassoPoints.Count == 0 || lassoPoints[^1] != final) lassoPoints.Add(final);
            }
            if (painting && brushRaster != null)
                AddBrushReleasePoint(view.ToImageUnclamped(e.GetPosition(view)));
            else if (painting && eraserPassPoints != null && HasCurrentStrokeTarget())
                PaintRulerEraser(view.ToImageUnclamped(e.GetPosition(view)));
            else if (allLayerErase != null)
                PaintEraserSegment(lastPaint, view.ToImageUnclamped(e.GetPosition(view)));
            EndInteractions();
        }

        private void EndInteractions()
        {
            if (panning) panning = false;
            CancelAreaPainting();
            FinishRetouch();
            FinishRecolor();
            FinishCloneStamp();
            if (painting) FinishStroke();
            if (selecting) FinishSelection();
        }

        private void OnViewWheel(object sender, PointerWheelEventArgs e)
        {
            if (doc == null || (HasCanvasDraft && placement == null && selectionTransform == null && !HasTextDraft && !HasWarp)) return;
            var point = e.GetPosition(view);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                view.ZoomAt(point, Math.Pow(1.2, e.Delta.Y));
            }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                view.PanX += e.Delta.Y * 60;
            }
            else
            {
                view.PanY += e.Delta.Y * 60;
            }
            if (selectionTransform != null) RefreshSelectionTransformPreview();
            else if (placement != null) RefreshPlacementPreview();
            else if (HasTextDraft) RefreshTextDraft();
            else if (HasWarp) RefreshWarpPreview();
            view.RefreshCursor();
            UpdateStatus();
            e.Handled = true;
        }

        // ------------------------------------------------------------ painting
        private void BeginStroke(SD.PointF at, bool rightButton = false)
        {
            painting = true;
            strokeDocument = doc;
            strokeLayer = doc.Active;
            strokeBitmap = strokeLayer.Bmp;
            bool eraseAcrossLayers = tool == PaintTool.Eraser && allLayerErasePointer != null;
            // Document selection operations replace this buffer instead of mutating it.
            strokeSelection = eraseAcrossLayers ? null : doc.Mask;
            strokeOriginal = strokeSelection != null ? Px.Get(strokeLayer.Bmp) : null;
            strokeColor = tool == PaintTool.Pencil ? PencilColor(rightButton, primary, secondary) : primary;
            brushFiltered = at;
            if (tool is PaintTool.Brush or PaintTool.Eraser)
                strokeRuler = CreatePaintGuideStroke(at);
            if (tool == PaintTool.Brush)
            {
                BrushPresetRaster MakeRaster() => new(strokeLayer.Bmp, doc.W, doc.H, brushPreset, primary, secondary,
                    brushSize, brushHardness, opacity, this.FindControl<ToggleButton>("BrushAntialias").IsChecked == true,
                    pressure: penStrokePointer != null ? penPressureSettings : default,
                    usePresetPressure: penStrokePointer != null, allowEndTaper: strokeRuler == null || strokeRuler.Passes <= 1,
                    pigmentSelection: strokeSelection, touch: strokeDocument.Touch);
                brushRaster = MakeRaster();
                brushRateTime = 0;
                brushRate = 0;
                if (strokeRuler?.Passes > 1)
                {
                    rulerBrushRasters = new BrushPresetRaster[strokeRuler.Passes - 1];
                    for (int i = 0; i < rulerBrushRasters.Length; i++) rulerBrushRasters[i] = MakeRaster();
                }
                AddMappedBrushPoint(at);
                if (brushRaster.UsesInkDwell && strokeRuler == null)
                    brushDwell = new BrushDwellTimer(at, brushRaster.InkDwellLimit, elapsed =>
                    {
                        if (!painting || brushRaster == null || !HasCurrentStrokeTarget() || !IsVisible) return;
                        if (!brushRaster.ApplyInkDwell(elapsed)) return;
                        view.RefreshFromDocument();
                    });
                view.RefreshFromDocument();
                return;
            }
            bool antialias = HasWidthOptions && this.FindControl<ToggleButton>("BrushAntialias").IsChecked == true;
            if (eraseAcrossLayers)
                allLayerErase = new AllLayerEraseStroke(doc, (float)(brushSize / 2), antialias);
            else
            {
                strokeGraphics = SD.Graphics.FromImage(strokeLayer.Bmp);
                strokeGraphics.SmoothingMode = tool != PaintTool.Pencil && antialias
                    ? SD.Drawing2D.SmoothingMode.AntiAlias : SD.Drawing2D.SmoothingMode.None;
                strokeGraphics.CompositingMode = tool == PaintTool.Eraser
                    ? SD.Drawing2D.CompositingMode.SourceCopy : SD.Drawing2D.CompositingMode.SourceOver;
            }
            lastPaint = at;
            if (tool == PaintTool.Pencil) PencilDab(at, at);
            else if (strokeRuler != null)
            {
                eraserPassPoints = new SD.PointF[strokeRuler.Passes];
                PaintRulerEraser(at, initial: true);
            }
            else Dab(at);
            view.RefreshFromDocument();
        }

        // History restore can dispose and replace every layer bitmap while the
        // pointer is still down. An old stroke must not paint or commit to it.
        private bool HasCurrentStrokeTarget() =>
            strokeDocument != null && ReferenceEquals(doc, strokeDocument) &&
            strokeLayer != null && (uint)doc.Cur < (uint)doc.Layers.Count && ReferenceEquals(doc.Active, strokeLayer) &&
            ReferenceEquals(strokeLayer.Bmp, strokeBitmap);

        private void PaintTo(SD.PointF at)
        {
            if (allLayerErase == null && !HasCurrentStrokeTarget()) return;
            if (brushRaster != null)
            {
                UpdateBrushPath(at);
                view.RefreshFromDocument();
                return;
            }
            if (tool == PaintTool.Pencil)
            {
                PencilDab(lastPaint, at);
                lastPaint = at;
                view.RefreshFromDocument();
                return;
            }
            if (eraserPassPoints != null)
            {
                brushFiltered = BrushFilterPoint(brushFiltered, at, brushPreset,
                    this.FindControl<ToggleButton>("BrushSmoothing")?.IsChecked != false);
                PaintRulerEraser(brushFiltered);
                view.RefreshFromDocument();
                return;
            }
            PaintEraserSegment(lastPaint, at);
            lastPaint = at;
            view.RefreshFromDocument();
        }

        private void UpdateBrushPath(SD.PointF at)
        {
            // Advance (1 - stabilization) toward the raw pointer, then let the
            // release point through unchanged in AddBrushReleasePoint.
            brushFiltered = BrushFilterPoint(brushFiltered, at, brushPreset,
                this.FindControl<ToggleButton>("BrushSmoothing")?.IsChecked != false);
            AddMappedBrushPoint(brushFiltered);
            brushDwell?.Observe(at);
        }

        private void PaintEraserSegment(SD.PointF from, SD.PointF at)
        {
            double dx = at.X - from.X, dy = at.Y - from.Y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            double step = Math.Max(0.5, brushSize * 0.25);
            int count = Math.Max(1, (int)Math.Ceiling(distance / step));
            for (int i = 1; i <= count; i++)
            {
                float t = i / (float)count;
                Dab(new SD.PointF(from.X + (float)(dx * t), from.Y + (float)(dy * t)));
            }
        }

        private void PaintRulerEraser(SD.PointF raw, bool initial = false)
        {
            if (strokeRuler.TraceCurve(raw, point =>
            {
                if (initial) Dab(point);
                else PaintEraserSegment(eraserPassPoints[0], point);
                eraserPassPoints[0] = point;
                initial = false;
            })) return;
            var main = strokeRuler.Point(raw, 0);
            for (int i = 0; i < eraserPassPoints.Length; i++)
            {
                var point = i == 0 ? main : strokeRuler.Point(raw, i);
                if (i == 0 || point != main)
                {
                    if (initial) Dab(point);
                    else PaintEraserSegment(eraserPassPoints[i], point);
                }
                eraserPassPoints[i] = point;
            }
        }

        private void AddMappedBrushPoint(SD.PointF raw)
        {
            if (brushRaster == null || !HasCurrentStrokeTarget()) return;
            if (brushRaster.UsesSpeed)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (brushRateTime != 0 && raw != brushRatePoint)
                {
                    float dx = raw.X - brushRatePoint.X, dy = raw.Y - brushRatePoint.Y;
                    double ms = Math.Max(8, System.Diagnostics.Stopwatch.GetElapsedTime(brushRateTime, now).TotalMilliseconds);
                    float relative = Math.Clamp(MathF.Sqrt(dx * dx + dy * dy) / (float)ms, 0, 1);
                    brushRate = brushRate * .4f + relative * .6f;
                }
                brushRateTime = now;
                brushRatePoint = raw;
            }
            if (strokeRuler?.TraceCurve(raw, point => brushRaster.Add(point, penRawPressure, brushRate)) == true) return;
            var main = strokeRuler?.Point(raw, 0) ?? raw;
            brushRaster.Add(main, penRawPressure, brushRate);
            if (rulerBrushRasters == null) return;
            for (int i = 0; i < rulerBrushRasters.Length; i++)
            {
                var point = strokeRuler.Point(raw, i + 1);
                if (point != main) rulerBrushRasters[i].Add(point, penRawPressure, brushRate);
            }
        }

        internal static SD.PointF BrushFilterPoint(SD.PointF filtered, SD.PointF raw, BrushPreset preset, bool smoothing)
        {
            if (!smoothing) return raw;
            float stabilization = Math.Clamp(preset?.Stabilization ?? 0f, 0f, .95f);
            return new SD.PointF(
                filtered.X + (raw.X - filtered.X) * (1 - stabilization),
                filtered.Y + (raw.Y - filtered.Y) * (1 - stabilization));
        }

        internal static SD.Point PencilPixel(SD.PointF point) =>
            new((int)Math.Floor(point.X), (int)Math.Floor(point.Y));

        internal static SColor PencilColor(bool rightButton, SColor primaryColor, SColor secondaryColor) =>
            rightButton ? secondaryColor : primaryColor;

        // Port of Pencil.Dab: floor-snapped, aliased 1px segments that never consult
        // brush width or antialiasing. Opacity is a Linux-only extension; the default
        // 100% matches the original opaque pen exactly.
        internal static void PencilSegment(SD.Graphics graphics, SD.PointF a, SD.PointF b, SColor color)
        {
            var smoothing = graphics.SmoothingMode;
            graphics.SmoothingMode = SD.Drawing2D.SmoothingMode.None;
            try
            {
                var pa = PencilPixel(a);
                var pb = PencilPixel(b);
                if (pa == pb)
                {
                    using var brush = new SD.SolidBrush(color);
                    graphics.FillRectangle(brush, pa.X, pa.Y, 1, 1);
                }
                else
                {
                    using var pen = new SD.Pen(color, 1);
                    graphics.DrawLine(pen, pa.X + 0.5f, pa.Y + 0.5f, pb.X + 0.5f, pb.Y + 0.5f);
                }
            }
            finally { graphics.SmoothingMode = smoothing; }
        }

        private void PencilDab(SD.PointF a, SD.PointF b)
        {
            if (strokeGraphics == null) return;
            int alpha = (int)Math.Round(strokeColor.A * opacity);
            PencilSegment(strokeGraphics, a, b, SColor.FromArgb(alpha, strokeColor.R, strokeColor.G, strokeColor.B));
            var start = PencilPixel(a);
            var end = PencilPixel(b);
            doc.Touch(SD.Rectangle.FromLTRB(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                Math.Max(start.X, end.X) + 1, Math.Max(start.Y, end.Y) + 1));
        }

        private void AddBrushReleasePoint(SD.PointF at)
        {
            if (brushRaster == null || !HasCurrentStrokeTarget()) return;
            AddMappedBrushPoint(at);
            view.RefreshFromDocument();
        }

        private void Dab(SD.PointF at)
        {
            if (allLayerErase != null)
            {
                allLayerErase.Dab(at);
                return;
            }
            if (strokeGraphics == null) return;
            float radius = (float)(brushSize / 2);
            float reach = radius;
            int alpha = (int)Math.Round(255 * opacity);
            SColor color = tool == PaintTool.Eraser
                ? SColor.FromArgb(0, 0, 0, 0)
                : SColor.FromArgb(alpha, primary.R, primary.G, primary.B);
            if (brushSize >= 6 && tool != PaintTool.Eraser)
            {
                SColor softColor = SColor.FromArgb((int)(alpha * 0.3), primary.R, primary.G, primary.B);
                using var soft = new SD.SolidBrush(softColor);
                float outer = radius * 1.35f;
                strokeGraphics.FillEllipse(soft, at.X - outer, at.Y - outer, outer * 2, outer * 2);
                reach = outer;
            }
            using var brush = new SD.SolidBrush(color);
            strokeGraphics.FillEllipse(brush, at.X - radius, at.Y - radius, radius * 2, radius * 2);
            // Include the antialiased edge of both ellipses.
            reach += 1;
            doc.Touch(SD.Rectangle.FromLTRB((int)MathF.Floor(at.X - reach), (int)MathF.Floor(at.Y - reach),
                (int)MathF.Ceiling(at.X + reach), (int)MathF.Ceiling(at.Y + reach)));
        }

        private void FinishStroke()
        {
            var pen = penStrokePointer;
            penStrokePointer = null;
            penRawPressure = 1f;
            painting = false;
            bool currentTarget = HasCurrentStrokeTarget();
            if (currentTarget)
            {
                brushRaster?.Finish();
                if (rulerBrushRasters != null)
                    foreach (var pass in rulerBrushRasters) pass.Finish();
            }
            bool isBrushStroke = brushRaster != null;
            bool changed = brushRaster?.Modified == true || rulerBrushRasters?.Any(pass => pass.Modified) == true;
            brushDwell?.Stop();
            brushDwell = null;
            brushRaster = null;
            brushRateTime = 0;
            strokeRuler = null;
            rulerBrushRasters = null;
            eraserPassPoints = null;
            strokeGraphics?.Dispose();
            strokeGraphics = null;
            var layer = strokeLayer;
            strokeDocument = null;
            strokeLayer = null;
            strokeBitmap = null;
            var throughStroke = allLayerErase;
            var throughPointer = allLayerErasePointer;
            allLayerErase = null;
            allLayerErasePointer = null;
            bool trackedCommit = false;
            if (throughStroke != null)
            {
                throughStroke.Finish();
                if (throughPointer?.Captured == view) throughPointer.Capture(null);
            }
            else if (currentTarget)
            {
                if (strokeOriginal != null && (!isBrushStroke || changed))
                {
                    var current = Px.Get(layer.Bmp);
                    bool restored = false;
                    changed = false;
                    for (int i = 0; i < current.Length; i++)
                    {
                        int m = strokeSelection[i], before = strokeOriginal[i], painted = current[i];
                        int clipped = m == 255 ? painted : m == 0 ? before : Px.Lerp(before, painted, m);
                        restored |= clipped != painted;
                        changed |= clipped != before;
                        current[i] = clipped;
                    }
                    if (restored)
                    {
                        Px.Set(layer.Bmp, current);
                        doc.Touch();
                    }
                }
                if (!isBrushStroke || changed)
                {
                    // Ordinary dabs report their bounds. Selection reconciliation, alpha lock,
                    // compact ink and editable metadata can still change pixels outside those bounds.
                    var settings = layer.Settings;
                    trackedCommit = strokeOriginal == null && layer.Ink == null && !layer.IsClipped && !settings.AlphaLock &&
                        settings.Text == null && settings.Shape == null && settings.ComicPanels == null &&
                        settings.VectorInk == null;
                    if (!trackedCommit) doc.Touch();
                    doc.Commit(tool == PaintTool.Eraser ? "Eraser" : tool == PaintTool.Pencil ? "Pencil" : "Brush",
                        brushRegionsTracked: trackedCommit);
                }
            }
            strokeOriginal = null;
            strokeSelection = null;
            if (pen?.Captured == view) pen.Capture(null);
            if (trackedCommit) view.RefreshFromDocument();
            else view.Refresh();
        }

        private void FloodFill(SD.PointF at)
        {
            int x = Math.Clamp((int)Math.Floor(at.X), 0, doc.W - 1), y = Math.Clamp((int)Math.Floor(at.Y), 0, doc.H - 1);
            var original = Px.Get(doc.Active.Bmp);
            var pixels = (int[])original.Clone();
            var region = CreateToolFloodMask(doc, x, y, original);
            if (region == null || !region.Any(amount => amount != 0)) return;
            int color = SColor.FromArgb((int)Math.Round(255 * opacity), primary.R, primary.G, primary.B).ToArgb();
            for (int i = 0; i < pixels.Length; i++)
            {
                if (region[i] == 0) continue;
                pixels[i] = Px.Over(original[i], color);
            }
            Px.Set(doc.Active.Bmp, pixels);
            doc.ClipRestore(original, new SD.Rectangle(0, 0, doc.W, doc.H));
            doc.Touch();
            doc.Commit("Paint Bucket");
            view.Refresh();
        }

        private void SampleColor(SD.PointF at)
        {
            int x = Math.Clamp((int)at.X, 0, doc.W - 1);
            int y = Math.Clamp((int)at.Y, 0, doc.H - 1);
            SColor? pixel = SamplesReference ? SampleReferencePixel(doc, x, y)
                : (SampleImage ? doc.Composite() : doc.Active.Bmp).GetPixel(x, y);
            if (pixel is not { } color) return;
            primary = SColor.FromArgb(255, color.R, color.G, color.B);
            UpdateSwatches();
        }

        private void BeginSelection(SD.PointF at, bool rightButton, KeyModifiers modifiers)
        {
            selecting = true;
            selectionStart = at;
            selectionMode = SelectionOption;
            if (modifiers.HasFlag(KeyModifiers.Control)) selectionMode = SelMode.Add;
            if (modifiers.HasFlag(KeyModifiers.Alt)) selectionMode = SelMode.Subtract;
            if (rightButton) selectionMode = SelMode.Subtract;
            if (tool == PaintTool.LassoSelect)
            {
                lassoPoints = new List<SD.PointF> { at };
                view.SelectionPreview = null;
                view.SelectionPolygon = new[] { at };
            }
            else
            {
                lassoPoints = null;
                view.SelectionPolygon = null;
                view.SelectionPreview = (new Rect(at.X, at.Y, 0, 0), tool == PaintTool.EllipseSelect);
            }
        }

        private void ApplyWand(SD.PointF at, KeyModifiers modifiers)
        {
            if (doc == null) return;
            var seed = new SD.Point(
                Math.Clamp((int)Math.Floor(at.X), 0, doc.W - 1),
                Math.Clamp((int)Math.Floor(at.Y), 0, doc.H - 1));
            var mask = CreateToolFloodMask(doc, seed.X, seed.Y);
            if (mask == null) return;
            var mode = SelectionOption;
            if (modifiers.HasFlag(KeyModifiers.Control)) mode = SelMode.Add;
            if (modifiers.HasFlag(KeyModifiers.Alt)) mode = SelMode.Subtract;
            doc.SetSelection(mask, mode);
            doc.Commit("Magic Wand", pixels: false, selectionOnly: true);
            view.Refresh();
            UpdateStatus();
        }

        private void FinishSelection()
        {
            selecting = false;
            var lasso = lassoPoints;
            lassoPoints = null;
            var preview = view.SelectionPreview;
            view.SelectionPreview = null;
            view.SelectionPolygon = null;
            if (tool == PaintTool.LassoSelect)
            {
                FinishLasso(lasso);
                return;
            }
            if (doc == null || preview is not { } marquee || marquee.Bounds.Width < 1 || marquee.Bounds.Height < 1)
            {
                Deselect();
                return;
            }
            var rect = marquee.Bounds;
            int x0 = Math.Clamp((int)Math.Floor(rect.X), 0, doc.W - 1);
            int y0 = Math.Clamp((int)Math.Floor(rect.Y), 0, doc.H - 1);
            int x1 = Math.Clamp((int)Math.Ceiling(rect.Right), x0 + 1, doc.W);
            int y1 = Math.Clamp((int)Math.Ceiling(rect.Bottom), y0 + 1, doc.H);
            var mask = new byte[doc.W * doc.H];
            bool ellipse = marquee.Ellipse;
            double cx = (x0 + x1) / 2.0, cy = (y0 + y1) / 2.0;
            double rx = Math.Max(0.5, (x1 - x0) / 2.0), ry = Math.Max(0.5, (y1 - y0) / 2.0);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    if (ellipse && (x + 0.5 - cx) * (x + 0.5 - cx) / (rx * rx) + (y + 0.5 - cy) * (y + 0.5 - cy) / (ry * ry) > 1)
                        continue;
                    mask[y * doc.W + x] = 255;
                }
            doc.SetSelection(mask, selectionMode);
            doc.Commit(ellipse ? "Ellipse Select" : "Rectangle Select", pixels: false, selectionOnly: true);
        }

        private void FinishLasso(List<SD.PointF> points)
        {
            if (doc == null) return;
            var mask = SelectionGestures.CreateLassoMask(doc, points);
            if (mask == null)
            {
                // WinForms SelTool clears the mask and records a deselect for a degenerate lasso.
                doc.Mask = null;
                doc.Commit("Deselect", pixels: false, selectionOnly: true);
            }
            else
            {
                doc.SetSelection(mask, selectionMode);
                doc.Commit("Lasso Select", pixels: false, selectionOnly: true);
            }
            view.Refresh();
            UpdateStatus();
        }

        private void CancelSelectionGesture()
        {
            if (!selecting && lassoPoints == null && view?.SelectionPolygon == null) return;
            selecting = false;
            lassoPoints = null;
            if (view == null) return;
            view.SelectionPreview = null;
            view.SelectionPolygon = null;
            view.InvalidateVisual();
        }

        private void Deselect()
        {
            view.SelectionPreview = null;
            view.SelectionPolygon = null;
            view.InvalidateVisual();
            if (doc == null || !doc.HasSel) return;
            if (painting) FinishStroke();
            doc.SetSelection(null, SelMode.Replace);
            doc.Commit("Deselect All", pixels: false, selectionOnly: true);
        }

        // ------------------------------------------------------------ layer panel
        private void OnLayerSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncing || doc == null || sender is not ListBox list || list.SelectedIndex < 0) return;
            ApplyLayerRowSelection(list, e);
        }

        private void OnLayerOpacityChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (syncing || doc == null) return;
            float opacity = (float)Math.Clamp(e.NewValue / 100.0, 0, 1);
            if (doc.Active.Opacity == opacity) return;
            layerOpacityBeforeEdit ??= doc.Active.Opacity;
            doc.Active.Opacity = opacity;
            // Opacity changes the composite, not the layer's stored pixels.
            doc.InvalidateComposite();
            view.Refresh();
        }

        private void CommitLayerOpacity()
        {
            if (layerOpacityBeforeEdit is not float before || doc == null) return;
            layerOpacityBeforeEdit = null;
            if (doc.Active.Opacity != before) doc.Commit("Layer Opacity", pixels: false);
        }

        private void OnBlendChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncing || doc == null) return;
            int index = this.FindControl<ComboBox>("BlendBox").SelectedIndex;
            if (index < 0 || doc.Active.Blend == (BlendMode)index) return;
            CommitLayerOpacity();
            doc.Active.Blend = (BlendMode)index;
            doc.Commit("Blend Mode", pixels: false);
        }

        private void OnLayerVisibleChanged(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (syncing || doc == null) return;
            SetLayerVisibility(doc.Active, this.FindControl<CheckBox>("LayerVisible").IsChecked == true);
        }

        private void OnLayerEyeClicked(object sender, RoutedEventArgs e)
        {
            if (syncing || doc == null || sender is not ToggleButton { DataContext: LayerRow row }) return;
            var layer = doc.Layers.Find(candidate => candidate.EditIdentity == row.Identity);
            if (layer == null) return;
            SetLayerVisibility(layer, !layer.Visible);
            e.Handled = true;
        }

        private void SetLayerVisibility(Layer layer, bool visible)
        {
            if (layer.Visible == visible) return;
            // Opacity, if still being edited, belongs to its own undo step.
            CommitLayerOpacity();
            layer.Visible = visible;
            // Commit invalidates the composite and refreshes both visibility controls
            // without dirtying a layer bitmap or changing the active layer.
            doc.Commit("Layer Visibility", pixels: false);
        }

        // ------------------------------------------------------------ layer commands
        private void OnAddLayer(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.AddLayer();
            view.Refresh();
        }

        private void OnDuplicateLayer(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.DuplicateLayer();
            view.Refresh();
        }

        private void OnDeleteLayer(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.DeleteLayer();
            view.Refresh();
        }

        private void OnLayerUp(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.MoveLayer(1);
            view.Refresh();
        }

        private void OnLayerDown(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.MoveLayer(-1);
            view.Refresh();
        }

        private void OnMergeDown(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            if (doc.Cur > 0 && doc.Active.Settings.Draft != doc.Layers[doc.Cur - 1].Settings.Draft)
            {
                _ = Dialogs.Info(this, "Merge layers", "A draft can only merge with another draft. Remove its draft flag to include it in the result.");
                return;
            }
            doc.MergeDown();
            view.Refresh();
        }

        private void OnFlatten(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.Flatten();
            view.Refresh();
        }

        // ------------------------------------------------------------ edit commands
        private void OnUndo(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Undo();
        private void OnRedo(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Redo();

        private void OnCopy(object sender, Avalonia.Interactivity.RoutedEventArgs e) => CopySelection(cut: false);
        private void OnCut(object sender, Avalonia.Interactivity.RoutedEventArgs e) => CopySelection(cut: true);
        private void OnCopyMerged(object sender, Avalonia.Interactivity.RoutedEventArgs e) => CopySelection(cut: false, merged: true);
        private void OnPaste(object sender, Avalonia.Interactivity.RoutedEventArgs e) => PasteClipboard(0);
        private void OnPasteNewLayer(object sender, Avalonia.Interactivity.RoutedEventArgs e) => PasteClipboard(1);
        private void OnPasteNewImage(object sender, Avalonia.Interactivity.RoutedEventArgs e) => PasteClipboard(2);

        private void OnEraseSelection(object sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            EditSelectionPixels("Erase Selection", 0);

        private void OnFillSelection(object sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            EditSelectionPixels("Fill Selection", primary.ToArgb());

        private void EditSelectionPixels(string name, int color)
        {
            if (doc == null) return;
            var bitmap = doc.Active.Bmp;
            var result = new int[doc.W * doc.H];
            Array.Fill(result, color);
            if (doc.HasSel) result = doc.ApplyMask(Px.Get(bitmap), result);
            Px.Set(bitmap, result);
            doc.Touch();
            doc.Commit(name);
        }

        private void Undo()
        {
            if (ActivePrecisionPane is { } precision)
            {
                precision.FinishActiveStroke();
                precision.StepHistory(undoing: true);
                return;
            }
            if (doc == null) return;
            CommitLayerOpacity();
            if (painting) FinishStroke();
            doc.Undo();
            view.Refresh();
        }

        private void Redo()
        {
            if (ActivePrecisionPane is { } precision)
            {
                precision.FinishActiveStroke();
                precision.StepHistory(undoing: false);
                return;
            }
            if (doc == null) return;
            CommitLayerOpacity();
            if (painting) FinishStroke();
            doc.Redo();
            view.Refresh();
        }

        private void OnSelectAll(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.SelectAll();
            doc.Commit("Select All", pixels: false, selectionOnly: true);
        }

        private void OnDeselect(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Deselect();

        private void OnInvertSelection(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (doc == null) return;
            doc.InvertSelection();
            doc.Commit("Invert Selection", pixels: false, selectionOnly: true);
        }

        // ------------------------------------------------------------ image commands
        private async void OnResize(object sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            await ShowResizeDialog();

        private async void OnCanvasSize(object sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            await ShowCanvasSizeDialog();

        private void OnRotateCw(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Rotate(90);
        private void OnRotateCcw(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Rotate(270);
        private void OnRotate180(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Rotate(180);

        private void Rotate(int degrees)
        {
            if (doc == null) return;
            doc.Rotate(degrees);
            view.Fit();
            view.Refresh();
            UpdateStatus();
        }

        private void OnFlipH(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Flip(true);
        private void OnFlipV(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Flip(false);

        private void Flip(bool horizontal)
        {
            if (doc == null) return;
            doc.FlipImage(horizontal);
            view.Refresh();
        }

        // ------------------------------------------------------------ effects
        private async void OnRepeatLastEffect(object sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            await RepeatLastEffectAsync();

        private void OnSelectionBrushTool(object sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            SelectTool((int)PaintTool.SelectionBrush);

        private async Task ApplyEffect(Effect effect)
        {
            if (effect == null || await TryRunSpecialEffectAsync(effect)) return;
            var tab = activeTab;
            if (tab == null || effect.Run == null) return;

            // Finish painting, gradients, shapes and placements before the immutable source
            // is captured so a live preview can never overwrite a pending canvas edit.
            EndInteractions();
            FinishCanvasDraft();
            if (!documents.Contains(tab)) return;

            if (tab.Document.Active.Settings.Adjustment != null)
            {
                await Dialogs.Info(this, "Adjustment layer",
                    "Edit this layer's adjustment settings, or choose a raster layer.");
                return;
            }

            if (effect.Ps.Length == 0 && effect.PluginEffectId == null)
            {
                await ApplyEffectImmediately(tab, effect);
                return;
            }

            await ShowEffectPreview(tab, effect);
        }

        // ------------------------------------------------------------ file commands
        private static FilePickerFileType[] OpenTypes() => new[]
        {
            new FilePickerFileType("Images and layered projects") { Patterns = DocumentIo.OpenPatternsWithCodecs.Split(';').Concat(new[] { "*.gmp16", "*.GMP16" }).ToArray() },
            new FilePickerFileType("GMPDT 16-bit layered project") { Patterns = new[] { "*.gmp16", "*.GMP16" } },
            new FilePickerFileType("All files") { Patterns = new[] { "*" } },
        };

        private static FilePickerFileType[] SaveTypes() => new[]
        {
            new FilePickerFileType("OpenRaster (layered)") { Patterns = new[] { "*.ora" } },
            new FilePickerFileType("Photoshop PSD (layered RGB)") { Patterns = new[] { "*.psd" } },
            new FilePickerFileType("PNG image") { Patterns = new[] { "*.png" } },
            new FilePickerFileType("JPEG image") { Patterns = new[] { "*.jpg", "*.jpeg" } },
            new FilePickerFileType("BMP image") { Patterns = new[] { "*.bmp" } },
            new FilePickerFileType("GIF image") { Patterns = new[] { "*.gif" } },
            new FilePickerFileType("WebP image") { Patterns = new[] { "*.webp" } },
#if MAGICK_CODECS
            new FilePickerFileType("TIFF image") { Patterns = new[] { "*.tif", "*.tiff" } },
            new FilePickerFileType("Other formats") { Patterns = new[] { "*.avif", "*.jxl", "*.qoi", "*.tga", "*.jp2", "*.dds", "*.ico" } },
#endif
        };

        internal static FilePickerFileType[] ExportTypes(CodecPluginRegistry codecs)
        {
            var additions = codecs.ExportCodecs().Select(codec =>
                new FilePickerFileType(codec.Descriptor.DisplayName + " (codec pack)")
                {
                    Patterns = codec.Descriptor.ExportExtensions.Select(ext => "*" + ext).ToArray()
                }).Where(type => type.Patterns?.Count > 0);
            return SaveTypes().Skip(2).Concat(additions).ToArray();
        }

        internal static string CompleteExportPath(string path, FilePickerFileType selected)
        {
            if (!string.IsNullOrEmpty(Path.GetExtension(path))) return path;
            string pattern = selected?.Patterns?.FirstOrDefault();
            return path + (pattern != null && pattern.StartsWith("*.", StringComparison.Ordinal) &&
                pattern.Length > 2 && pattern[2..].All(char.IsAsciiLetterOrDigit) ? pattern[1..] : ".png");
        }

        private async void OnNew(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            var size = await Dialogs.NewImage(this);
            if (size is not { } target) return;
            try
            {
                AddDocument(new Document(target.Width, target.Height, target.White));
            }
            catch (Exception error)
            {
                await Dialogs.Info(this, "New Image Failed", error.Message);
            }
        }

        private async void OnOpen(object sender, Avalonia.Interactivity.RoutedEventArgs e) => await OpenAsync();

        private async Task OpenAsync()
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Image",
                AllowMultiple = true,
                FileTypeFilter = OpenTypes(),
            });
            foreach (var file in files)
            {
                if (windowClosed) return;
                string path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) continue;
                try
                {
                    if (await TryOpenPrecisionPathAsync(path)) continue;
                    if (!DocumentIo.CanOpen(path)) throw new NotSupportedException($"GMPDT cannot open {Path.GetFileName(path)}.");
                    AddDocument(await Task.Run(() => DocumentIo.Open(path)));
                }
                catch (Exception error)
                {
                    if (!windowClosed) await Dialogs.Info(this, "Open Failed", error.Message);
                }
            }
        }

        private async void OnSave(object sender, Avalonia.Interactivity.RoutedEventArgs e) => await SaveAsync(false);
        private async void OnSaveAs(object sender, Avalonia.Interactivity.RoutedEventArgs e) => await SaveAsync(true);

        private Task<bool> SaveAsync(bool saveAs)
        {
            if (ActivePrecisionPane is not { } precision) return SaveDocumentAsync(doc, saveAs);
            precision.FinishActiveStroke();
            return precision.SaveProjectAsync(saveAs);
        }

        internal static async Task<IStorageFolder> GetLinuxImageSaveFolderAsync(IStorageProvider storage)
        {
            if (!OperatingSystem.IsLinux()) return null;
            return await storage.TryGetWellKnownFolderAsync(WellKnownFolder.Pictures);
        }

        private async Task<bool> SaveDocumentAsync(Document document, bool saveAs)
        {
            if (document == null) return false;
            if (ReferenceEquals(document, doc)) CommitLayerOpacity();
            string path = document.FilePath;
            var (layeredOnly, requireOra, _) = GetSaveFormatRequirements(document);
            if (saveAs || string.IsNullOrEmpty(path) || (layeredOnly && !DocumentIo.IsLayeredFormat(path))
                || (requireOra && !Path.GetExtension(path).Equals(".ora", StringComparison.OrdinalIgnoreCase)))
            {
                using var pictures = await GetLinuxImageSaveFolderAsync(StorageProvider);
                if (windowClosed || !documents.Any(tab => tab.Document == document)) return false;
                using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = AnimatedSourceProtection.Applies(document) ? "Save a copy (animation frames are not edited here)"
                        : JpegSourceProtection.Applies(document) ? "Save a copy (JPEG photo metadata is not copied)" : "Save Image",
                    SuggestedFileName = Path.GetFileNameWithoutExtension(document.Name),
                    SuggestedStartLocation = pictures,
                    DefaultExtension = "ora",
                    // Confirm replacement after completing the final filename.
                    ShowOverwritePrompt = false,
                    FileTypeChoices = requireOra ? SaveTypes().Take(1).ToArray() : layeredOnly ? SaveTypes().Take(2).ToArray() : SaveTypes(),
                });
                return await SavePickedDocumentAsync(document, file?.TryGetLocalPath());
            }
            return await SaveDocumentToPathAsync(document, path, picked: false);
        }

        internal Task<bool> SavePickedDocumentAsync(Document document, string path)
        {
            if (string.IsNullOrEmpty(path)) return Task.FromResult(false);
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".ora";
            return SaveDocumentToPathAsync(document, path, picked: true);
        }

        private static (bool LayeredOnly, bool RequireOra, bool HasNativeCreativeMetadata)
            GetSaveFormatRequirements(Document document)
        {
            bool layeredOnly = document.Layers.Count > 1 || document.Layers.Any(layer => layer.RasterMask != null || layer.Settings.Draft);
            bool hasNativeCreativeMetadata = document.Layers.Any(layer => layer.Settings.HasNativeCreativeMetadata);
            bool requireOra = document.PrintProfile != null || hasNativeCreativeMetadata;
            return (layeredOnly, requireOra, hasNativeCreativeMetadata);
        }

        private async Task<bool> SaveDocumentToPathAsync(Document document, string path, bool picked)
        {
            var tab = documents.Find(item => item.Document == document);
            if (tab == null || windowClosed) return false;
            var (layeredOnly, requireOra, hasNativeCreativeMetadata) = GetSaveFormatRequirements(document);
            if (requireOra && !Path.GetExtension(path).Equals(".ora", StringComparison.OrdinalIgnoreCase))
            {
                if (hasNativeCreativeMetadata)
                    await Dialogs.Info(this, "Save Editable Project", "Use OpenRaster (.ora) to keep artwork frames, editable ink, and layer effect stacks. Use Export for a flattened copy.");
                else
                    await Dialogs.Info(this, "Save Print Document", "Use OpenRaster (.ora) to keep the document print profile. Use Studio → Export CMYK PSD for a printer-ready copy.");
                return false;
            }
            if (layeredOnly && !DocumentIo.IsLayeredFormat(path))
            {
                await Dialogs.Info(this, "Save Layered Image", "Use .ora or an 8-bit RGB .psd to keep layers and masks, or choose Export to write a flattened copy.");
                return false;
            }
            if (!DocumentIo.CanSave(Path.GetExtension(path)))
            {
                await Dialogs.Info(this, "Unsupported Format", "Choose OpenRaster or one of the listed image formats.");
                return false;
            }
            // A normal Save can replace its own file. A picked path can replace
            // only after confirmation; a late-arriving file must be left alone.
            bool overwrite = !picked || File.Exists(path);
            if (picked && overwrite)
            {
                var snapshot = document.Hist[document.HI];
                string originalPath = document.FilePath;
                if (!await Dialogs.Confirm(this, "Replace existing image?",
                    $"Replace {Path.GetFileName(path)} with this document?")) return false;
                if (windowClosed || !documents.Contains(tab)) return false;
                if (document.Hist[document.HI] != snapshot || document.FilePath != originalPath)
                {
                    if (tab == activeTab)
                        this.FindControl<TextBlock>("StatusLeft").Text = "Save canceled: the document changed. Save again to confirm.";
                    return false;
                }
            }
            try
            {
                DocumentIo.Save(document, path, overwrite);
                if (tab == activeTab)
                {
                    UpdateTitle();
                    this.FindControl<TextBlock>("StatusLeft").Text = "Saved " + Path.GetFileName(path);
                }
                else RefreshDocumentTab(tab);
                return true;
            }
            catch (Exception error)
            {
                await Dialogs.Info(this, "Save Failed", error.Message);
                return false;
            }
        }

        private async void OnExport(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (ActivePrecisionPane is { } precision)
            {
                precision.FinishActiveStroke();
                await precision.SavePngCopyAsync();
                return;
            }
            var document = doc;
            if (document == null) return;
            using var pictures = await GetLinuxImageSaveFolderAsync(StorageProvider);
            if (windowClosed || !documents.Any(tab => tab.Document == document)) return;
            var picked = await StorageProvider.SaveFilePickerWithResultAsync(new FilePickerSaveOptions
            {
                Title = JpegSourceProtection.CameraDetails(document) != null ? "Export a copy (JPEG camera details optional)"
                    : AnimatedSourceProtection.Applies(document) ? "Export a flattened copy (original animation is kept)"
                    : JpegSourceProtection.Applies(document) ? "Export a copy (JPEG photo metadata is not copied)" : "Export Flattened Image",
                SuggestedStartLocation = pictures,
                SuggestedFileName = Path.GetFileNameWithoutExtension(document.Name),
                // The selected type may add an extension after this dialog closes. Confirm the
                // actual destination ourselves, including for backends that return a bare stem.
                ShowOverwritePrompt = false,
                FileTypeChoices = ExportTypes(CodecPluginRegistry.Default),
            });
            using var file = picked.File;
            await ExportPickedImageAsync(document, file?.TryGetLocalPath(), picked.SelectedFileType);
        }

        internal async Task ExportPickedImageAsync(Document document, string pickedPath, FilePickerFileType selectedType)
        {
            if (string.IsNullOrEmpty(pickedPath)) return;
            string path = CompleteExportPath(pickedPath, selectedType);
            if (!documents.Any(tab => tab.Document == document)) return;
            try
            {
                LegacySourceProtection.RequireDifferentPath(document, path);
                JpegSourceProtection.RequireDifferentPath(document, path);
                AnimatedSourceProtection.RequireDifferentPath(document, path);
                // Freeze create-only vs. replace before any further dialogs or encoding. If a
                // new file appears later, the atomic writer must leave it alone.
                bool overwrite = File.Exists(path);
                var selectedPattern = selectedType?.Patterns?.FirstOrDefault();
                var selectedCodec = selectedPattern != null && selectedPattern.StartsWith("*.", StringComparison.Ordinal)
                    ? CodecPluginRegistry.Default.ReaderFor("image" + selectedPattern[1..]) : null;
                var codec = CodecPluginRegistry.Default.ReaderFor(path);
                if (selectedCodec != null && codec == null)
                    throw new InvalidDataException($"The selected format and filename disagree. Use a filename ending in {selectedPattern[1..]} for that format.");
                if (codec != null)
                {
                    var loaded = CodecPluginRegistry.Default.GetCodec(codec)
                        ?? throw new NotSupportedException("This codec package is not installed or failed to load.");
                    if (!loaded.Descriptor.CanEncode
                        || !loaded.Descriptor.ExportExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                        throw new NotSupportedException("This codec package extension supports import only. Choose an available export format.");
                    CodecPluginRegistry.Default.ValidateSize(codec, document.W, document.H);
                    string action = overwrite ? "Replace the existing file" : "Write a flattened copy";
                    var note = string.IsNullOrEmpty(loaded.Descriptor.ConversionNote)
                        ? loaded.Descriptor.DisplayName : loaded.Descriptor.ConversionNote;
                    if (!await Dialogs.Confirm(this, "Export image (codec package)",
                        $"{action}: {Path.GetFileName(path)}\n\n{note}")) return;
                }
                else if (overwrite && !await Dialogs.Confirm(this, "Replace existing export?",
                    $"Replace {Path.GetFileName(path)} with the exported image?")) return;
                var options = await ChooseJpegExportOptionsAsync(document, path);
                if (options is not { } jpeg || windowClosed || !documents.Any(tab => tab.Document == document)) return;
                using var flat = document.CopyExportComposite();
                await Task.Run(() => DocumentIo.Export(document, flat, path, jpeg.IncludeCameraDetails, overwrite, jpeg.Quality));
                if (doc == document) this.FindControl<TextBlock>("StatusLeft").Text = "Exported " + Path.GetFileName(path);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Export Failed", error.Message);
            }
        }

        private void OnExit(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Close();

        // ------------------------------------------------------------ view commands
        private void OnZoomIn(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Zoom(1.25);
        private void OnZoomOut(object sender, Avalonia.Interactivity.RoutedEventArgs e) => Zoom(0.8);

        private void Zoom(double factor)
        {
            CancelCanvasDraft();
            view.ZoomAt(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), factor);
            view.RefreshCursor();
            UpdateStatus();
        }

        private void OnFit(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            CancelCanvasDraft();
            view.Fit();
            UpdateStatus();
        }

        private void OnActualSize(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            CancelCanvasDraft();
            view.SetActualSize(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2));
            view.RefreshCursor();
            UpdateStatus();
        }

        private async void OnAbout(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            await Dialogs.Info(this, "About GMPDT",
                "GMPDT — layered raster editor.\n\nLinux port built with Avalonia and SkiaSharp. " +
                "OpenRaster (.ora) preserves layers; other formats export the flattened composite. " +
                "Effects and adjustments run on the CPU.");
        }

        // ------------------------------------------------------------ keyboard
        private async void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (ActivePrecisionPane != null && !IsPrecisionSharedShortcut(e)) return;
            // Let Avalonia's font ComboBox see the subsequent text-input event before
            // a tool shortcut can hide it or move focus away.
            if (IsFontPickerLetterKey(e)) return;
            if (brushSizeDragPointer != null && e.Key == Key.Escape)
            {
                SetBrushSizeDragValue(brushSizeDragStartValue);
                EndBrushSizeDrag();
                e.Handled = true;
                return;
            }
            if (allLayerErase != null) FinishStroke();
            if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.F1 or Key.F6)
            {
                e.Handled = true;
                if (e.Key == Key.F1) OnAbout(this, null);
                else OnToggleWorkspacePanels(this, null);
                return;
            }
            if (e.Key == Key.F4 && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                await ShowLayerProperties();
                return;
            }
            if (e.Source is TextBox) return;
            bool control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            if (HasWidthOptions && e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets)
            {
                int step = control ? 5 : 1;
                ChangeBrushSize(e.Key == Key.OemOpenBrackets ? -step : step);
                e.Handled = true;
                return;
            }
            if (NudgeSelectionTransform(e.KeyModifiers, e.Key))
            {
                e.Handled = true;
                return;
            }
            if (NudgePlacement(e.KeyModifiers, e.Key))
            {
                e.Handled = true;
                return;
            }
            if (control)
            {
                switch (e.KeyModifiers, e.Key)
                {
                    case (KeyModifiers.Control | KeyModifiers.Shift, Key.P):
                        if (ShortcutFocusIsTextInput(e.Source)) return;
                        e.Handled = true; await ShowCommandSearchAsync(); return;
                    case (KeyModifiers.Control | KeyModifiers.Shift, Key.X): OnCropSelection(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control | KeyModifiers.Shift, Key.N): OnAddLayer(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control | KeyModifiers.Shift, Key.D): OnDuplicateLayer(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control | KeyModifiers.Shift, Key.Delete): OnDeleteLayer(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control | KeyModifiers.Shift, Key.F): OnFlatten(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control | KeyModifiers.Shift, Key.R): OnCanvasSize(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.R): OnResize(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.H): OnRotateCcw(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.J): OnRotateCw(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.K): OnRotate180(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.M): OnMergeDown(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.F): e.Handled = true; await RepeatLastEffectAsync(); return;
                    case (KeyModifiers.Control, Key.B): OnFit(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.D0): OnActualSize(this, null); e.Handled = true; return;
                    case (KeyModifiers.Control, Key.OemTilde): OnTogglePixelGrid(this, null); e.Handled = true; return;
                }

                switch (e.Key)
                {
                    case Key.Z: Undo(); e.Handled = true; return;
                    case Key.Y: Redo(); e.Handled = true; return;
                    case Key.C: CopySelection(cut: false, merged: e.KeyModifiers.HasFlag(KeyModifiers.Shift)); e.Handled = true; return;
                    case Key.X: CopySelection(cut: true); e.Handled = true; return;
                    case Key.V: PasteClipboard(e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 2 : e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : 0); e.Handled = true; return;
                    case Key.N: OnNew(this, null); e.Handled = true; return;
                    case Key.O: await OpenAsync(); e.Handled = true; return;
                    case Key.S: await SaveAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift)); e.Handled = true; return;
                    case Key.W: e.Handled = true; await RequestWorkspaceTabCloseAsync(activeWorkspaceTab); return;
                    case Key.A: OnSelectAll(this, null); e.Handled = true; return;
                    case Key.D: Deselect(); e.Handled = true; return;
                    case Key.I when e.KeyModifiers == KeyModifiers.Control: OnInvertSelection(this, null); e.Handled = true; return;
                    case Key.OemPlus: Zoom(1.25); e.Handled = true; return;
                    case Key.OemMinus: Zoom(0.8); e.Handled = true; return;
                }
                return;
            }
            switch (e.Key)
            {
                case Key.B: SelectTool(0); e.Handled = true; break;
                case Key.E: SelectTool(1); e.Handled = true; break;
                case Key.P: SelectTool(2); e.Handled = true; break;
                case Key.F: SelectTool(3); e.Handled = true; break;
                case Key.G: SelectTool((int)PaintTool.Gradient); e.Handled = true; break;
                case Key.I: SelectTool(4); e.Handled = true; break;
                case Key.R: SelectTool(5); e.Handled = true; break;
                case Key.Z: SelectTool((int)PaintTool.Zoom); e.Handled = true; break;
                case Key.H: SelectTool((int)PaintTool.Pan); e.Handled = true; break;
                case Key.S: SelectTool((int)NextSelectionTool()); e.Handled = true; break;
                case Key.M: SelectTool((int)NextMoveTool()); e.Handled = true; break;
                case Key.C: SelectTool((int)PaintTool.Recolor); e.Handled = true; break;
                case Key.K: SelectTool((int)PaintTool.CloneStamp); e.Handled = true; break;
                case Key.T: SelectTool((int)PaintTool.Text); e.Handled = true; break;
                case Key.O: SelectTool((int)ShapeTools[(Array.IndexOf(ShapeTools, tool) + 1) % ShapeTools.Length]); e.Handled = true; break;
                case Key.Space: spaceDown = true; e.Handled = true; break;
                case Key.Enter when HasCanvasDraft: FinishCanvasDraft(); e.Handled = true; break;
                case Key.Escape when vectorInkDraft != null: CancelVectorInk(); e.Handled = true; break;
                case Key.Escape when InkWidthPicker:
                    this.FindControl<ToggleButton>("VectorInkWidthPicker").IsChecked = false;
                    UpdateStatus(); e.Handled = true; break;
                case Key.Escape when HasCanvasDraft: CancelCanvasDraft(); e.Handled = true; break;
                case Key.Escape when areaPainting != null: CancelAreaPainting(); e.Handled = true; break;
                case Key.Escape: Deselect(); e.Handled = true; break;
                case Key.Delete when e.KeyModifiers == KeyModifiers.None: OnEraseSelection(this, null); e.Handled = true; break;
                case Key.Back when e.KeyModifiers == KeyModifiers.None: OnFillSelection(this, null); e.Handled = true; break;
            }
        }

        private void OnWindowKeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space) spaceDown = false;
        }

        private void SelectTool(int index)
        {
            int slot = Array.IndexOf(WorkspaceToolOrder, index);
            if (slot < 0 && ShapeKind((PaintTool)index) >= 5)
                slot = Array.IndexOf(WorkspaceToolOrder, (int)PaintTool.Rectangle);
            if (slot < 0) return;
            var tools = this.FindControl<ListBox>("ToolBox");
            bool previous = syncing;
            syncing = true;
            try { tools.SelectedIndex = slot; }
            finally { syncing = previous; }
            ActivateWorkspaceTool(index);
        }

        private PaintTool NextSelectionTool()
        {
            int index = Array.IndexOf(SelectionTools, tool);
            return SelectionTools[(index + 1) % SelectionTools.Length];
        }

        private PaintTool NextMoveTool()
        {
            int index = Array.IndexOf(MoveTools, tool);
            return MoveTools[(index + 1) % MoveTools.Length];
        }

    }
}
