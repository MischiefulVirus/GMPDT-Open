// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace PaintClone;

internal sealed partial class HighDepthPngPane : UserControl, IDisposable
{
    private static readonly FilePickerFileType PngType = new("PNG image")
        { Patterns = new[] { "*.png", "*.PNG" }, MimeTypes = new[] { "image/png" } };

    private static readonly FilePickerFileType PsdInputType = new("Flattened 16-bit RGB PSD (raw or RLE)")
        { Patterns = new[] { "*.psd", "*.PSD" }, MimeTypes = new[] { "image/vnd.adobe.photoshop" } };

    private static readonly FilePickerFileType ProjectType = new("GMPDT 16-bit layered project")
        { Patterns = new[] { "*.gmp16", "*.GMP16" } };

    private readonly Window owner;
    private readonly TextBlock details, values, status;
    private readonly ComboBox layerChooser, layerBlend;
    private readonly CheckBox layerVisible, linearLight, clipToBelow;
    private readonly Button addMask, removeMask;
    private readonly CheckBox enableMask, editMask;
    private readonly NumericUpDown maskValue;
    private readonly NumericUpDown layerOpacity;
    private readonly Button layerAdd, layerBlank, layerRemove, layerUp, layerDown, applyLayer, saveProject;
    private bool updatingLayers;
    private int activeLayer;
    private readonly Image preview;
    private readonly Button newCanvas, open, save, horizontal, vertical, rotate;
    private readonly Button undo, redo, applyLevels, applyBlur;
    private readonly NumericUpDown black, white, gamma, blurRadius;
    private readonly ComboBox mode;
    private readonly TextBox ink;
    private readonly NumericUpDown diameter, strength;
    private HighDepthProject? project;
    // The saved revision marker never owns image data after it leaves history.
    private HighDepthProject.RevisionStamp? savedRevision;
    private PrecisionSaveTarget? saveTarget;
    private object documentGeneration = new();
    private const int MaxHistorySteps = 32;
    private const long MaxHistoryPixelBytes = 256L * 1024 * 1024;
    private readonly List<(HighDepthProject Project, int Active)> undoHistory = new();
    private readonly List<(HighDepthProject Project, int Active)> redoHistory = new();
    private HighDepthPng? Png => project?[activeLayer].Image;
    private HighDepthPng.PaintStroke? stroke;
    private PrecisionMaskStroke? maskStroke;
    private bool HasActiveStroke => stroke != null || maskStroke != null || smudgeStroke != null;
    private bool EditingMask => editMask.IsChecked == true && project?[activeLayer] is { Mask: not null, MaskEnabled: true, Visible: true };
    private IPointer? strokePointer;
    private Point lastStrokePoint;
    private long previewUpdated;
    private WriteableBitmap? bitmap;
    private PrecisionStrokeBackdrop? liveBackdrop;
    private string inputName = "Image";
    private bool busy, closed, confirmingReplacement;

    internal HighDepthPngPane(Window owner, Func<PenPressureSettings>? pressureSettings = null,
        CanvasSurroundMenu? surroundMenu = null)
    {
        this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
        getBrushPressure = pressureSettings ?? (() => (owner as MainWindow)?.CurrentPenPressureSettings ?? PenPressureSettings.Default);
        Focusable = true;
        newCanvas = new Button { Content = "New 16-bit Canvas…" };
        open = new Button { Content = "Open Precision Image / Project…" };
        saveProject = new Button { Content = "Save Layered Project…" };
        layerChooser = new ComboBox { MinWidth = 140, MaxWidth = 215 };
        AutomationProperties.SetName(layerChooser, "Precision layer");
        layerBlend = new ComboBox { ItemsSource = Enum.GetValues<HighDepthProject.Blend>(), SelectedIndex = 0 };
        AutomationProperties.SetName(layerBlend, "Precision layer blend mode");
        linearLight = new CheckBox { Content = "Linear sRGB" };
        ToolTip.SetTip(linearLight, "Blend in linear light for sRGB designs. Custom ICC profiles are not converted.");
        layerVisible = new CheckBox { Content = "Visible", IsChecked = true };
        clipToBelow = new CheckBox { Content = "Clip to Layer Below" };
        ToolTip.SetTip(clipToBelow, "This layer cannot draw outside its base layer's visible alpha.");
        clipToBelow.Click += (_, _) =>
            RunLayerEdit(current => current.SetClipping(activeLayer, clipToBelow.IsChecked == true), activeLayer,
                clipToBelow.IsChecked == true ? "Clipped this layer to its base." : "Removed layer clipping.");
        layerOpacity = Number("Layer opacity percent", 0, 100, 100, 0.1m, "0.00");
        layerBlank = new Button { Content = "New Layer" };
        layerAdd = new Button { Content = "Add PNG Layer…" };
        layerUp = new Button { Content = "Raise" };
        layerDown = new Button { Content = "Lower" };
        layerRemove = new Button { Content = "Remove Layer" };
        addMask = new Button { Content = "Add Mask" };
        removeMask = new Button { Content = "Remove Mask" };
        enableMask = new CheckBox { Content = "Enable Mask" };
        editMask = new CheckBox { Content = "Edit Mask" };
        maskValue = Number("Precision mask value", 0, 65535, 0, 1, "0");
        maskValue.ParsingNumberStyle = NumberStyles.Integer;
        ToolTip.SetTip(enableMask, "Apply the mask's opacity without changing its samples. Turning it off preserves the mask.");
        ToolTip.SetTip(editMask, "Paint only the mask with the current width and opacity. The stored color and alpha samples are unchanged.");
        ToolTip.SetTip(maskValue, "0 conceals the layer, 65535 reveals it. Intermediate values set partial opacity.");
        applyLayer = new Button { Content = "Apply Layer Settings" };
        save = new Button { Content = "Save PNG Copy…" };
        horizontal = new Button { Content = "Mirror Horizontally" };
        vertical = new Button { Content = "Mirror Vertically" };
        rotate = new Button { Content = "Rotate 90° Clockwise" };
        undo = new Button { Content = "Undo" };
        redo = new Button { Content = "Redo" };
        applyLevels = new Button { Content = "Apply Levels" };
        applyBlur = new Button { Content = "Gaussian Blur" };
        blurRadius = Number("Precision blur radius", 1, 16, 3, 1, "0");
        black = Number("Input black", 0, 65535, 0, 1, "0");
        white = Number("Input white", 0, 65535, 65535, 1, "0");
        gamma = Number("Midtone gamma", 0.1m, 10, 1, 0.05m, "0.00");
        mode = new ComboBox
        {
            ItemsSource = new[] { "Inspect", "Paint", "Erase", RectangleSelectionMode, PolygonSelectionMode, PrecisionWandMode, GradientMode, BucketFillMode, SmudgeMode },
            SelectedIndex = 0,
        };
        AutomationProperties.SetName(mode, "16-bit PNG mode");
        ink = new TextBox { Text = "1234ABCD6789", Watermark = "RRRRGGGGBBBB", Width = 126, MaxLength = 13 };
        AutomationProperties.SetName(ink, "16-bit RGB hex color");
        ToolTip.SetTip(ink, "Three four-digit hexadecimal samples: RRRRGGGGBBBB.");
        diameter = Number("Paint diameter", 1, 256, 12, 1, "0");
        strength = Number("Paint opacity percent", 0, 100, 100, 0.1m, "0.#####");
        details = new TextBlock { Text = "Open a 16-bit PNG to begin." };
        values = new TextBlock { Text = "Click the preview to inspect a source pixel." };
        AutomationProperties.SetName(values, "Exact 16-bit pixel values");
        status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        preview = new Image
        {
            Stretch = Stretch.Fill, Cursor = new Cursor(StandardCursorType.Cross),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        AutomationProperties.SetName(preview, "PNG inspection preview");
        preview.PointerPressed += PreviewPressed;
        preview.PointerMoved += PreviewMoved;
        preview.PointerReleased += async (_, e) =>
        {
            if (await TryFinishPrecisionGradientAsync(e)) return;
            if (TryEndPrecisionSelection(e)) { SetBusy(busy); return; }
            if (!ReferenceEquals(strokePointer, e.Pointer) ||
                e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) return;
            ContinueStroke(e, isRelease: true);
            EndStroke();
            e.Handled = true;
        };
        preview.PointerCaptureLost += (_, e) =>
        {
            OnGradientCaptureLost(e);
            OnPrecisionSelectionCaptureLost(e);
            if (ReferenceEquals(strokePointer, e.Pointer)) EndStroke();
        };

        var commands = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
        foreach (Button button in new[] { newCanvas, open, save, saveProject, horizontal, vertical, rotate, undo, redo }) commands.Children.Add(button);
        AttachPrecisionIccConversion(commands);
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10), Spacing = 6 };
        top.Children.Add(new TextBlock
        {
            Text = "Painting, Levels, and PNG export use all 16 bits per channel. The 8-bit screen preview is not color-managed and never changes the stored samples.",
            TextWrapping = TextWrapping.Wrap,
        });
        top.Children.Add(commands);
        top.Children.Add(CreatePrecisionZoomControls());
        var levels = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var control in new Control[] { new TextBlock { Text = "Levels", VerticalAlignment = VerticalAlignment.Center },
            Labeled("Black", black), Labeled("White", white), Labeled("Gamma", gamma), applyLevels, Labeled("Blur radius", blurRadius), applyBlur })
            levels.Children.Add(control);
        AttachPrecisionPointAdjustments(levels);
        AttachPrecisionFilterPreviews(levels);
        top.Children.Add(levels);
        var paint = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var control in new Control[] { mode, Labeled("RGB hex", ink),
            Labeled("Width", diameter), Labeled("Opacity %", strength) })
            paint.Children.Add(control);
        paint.Children.Add(CreateSmudgePickupControl());
        top.Children.Add(paint);
        top.Children.Add(CreatePaintStyleControls());
        top.Children.Add(CreatePrecisionSelectionControls());
        top.Children.Add(CreatePrecisionPolygonControls());
        top.Children.Add(CreatePrecisionWandControls());
        top.Children.Add(CreatePrecisionBucketControls());
        top.Children.Add(CreateGradientControls());
        var layers = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var control in new Control[] { layerChooser, layerBlank, layerAdd, layerUp, layerDown, layerRemove,
            layerVisible, Labeled("Layer opacity %", layerOpacity), layerBlend, applyLayer, linearLight, clipToBelow })
            layers.Children.Add(control);
        top.Children.Add(layers);
        var masks = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var control in new Control[] { addMask, removeMask, enableMask, editMask, Labeled("Mask value", maskValue) })
            masks.Children.Add(control);
        top.Children.Add(masks);
        top.Children.Add(details);
        top.Children.Add(values);
        var scroller = CreatePrecisionViewport(surroundMenu ?? (owner as MainWindow)?.CanvasSurround);
        var layout = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        layout.Children.Add(top);
        layout.Children.Add(status);
        layout.Children.Add(scroller);
        Content = layout;

        newCanvas.Click += async (_, _) => await CreateCanvasAsync();
        open.Click += async (_, _) => await OpenFileAsync();
        save.Click += async (_, _) => await SavePngCopyAsync();
        saveProject.Click += async (_, _) => await SaveProjectAsync();
        layerAdd.Click += async (_, _) => await AddLayer();
        layerBlank.Click += (_, _) => RunLayerEdit(current => current.Add(current[0].Image.BlankLayer(),
            $"Layer {current.Count + 1}"), project?.Count ?? 0, "Created a transparent layer.");
        layerChooser.SelectionChanged += (_, _) =>
        {
            if (updatingLayers || busy || HasActiveStroke || project == null || layerChooser.SelectedIndex < 0) return;
            activeLayer = layerChooser.SelectedIndex;
            ShowLayerSettings(resetMaskEdit: true);
            SetBusy(false);
            InspectPixel(0, 0);
        };
        linearLight.Click += (_, _) => RunLayerEdit(current => current.WithLinearLight(linearLight.IsChecked == true),
            activeLayer, "Updated the precision compositing space.");
        layerUp.Click += (_, _) => MoveLayer(1);
        layerDown.Click += (_, _) => MoveLayer(-1);
        layerRemove.Click += (_, _) =>
        {
            // Moving selection to another layer must not silently transfer the brush target.
            editMask.IsChecked = false;
            RunLayerEdit(current => current.Remove(activeLayer), Math.Max(0, activeLayer - 1), "Removed layer.");
        };
        addMask.Click += (_, _) =>
        {
            if (project?[activeLayer].Mask == null)
                RunLayerEdit(current => current.UpdateMask(activeLayer, PrecisionTileRaster.Blank(current.Width, current.Height, 1), enabled: true), activeLayer, "Added a fully revealing 16-bit layer mask.");
        };
        removeMask.Click += (_, _) =>
        {
            if (project?[activeLayer].Mask != null)
                RunLayerEdit(current => current.UpdateMask(activeLayer, null, enabled: false), activeLayer, "Removed the layer mask.");
        };
        enableMask.Click += (_, _) =>
        {
            if (project?[activeLayer] is not { Mask: not null } layer || layer.MaskEnabled == (enableMask.IsChecked == true)) return;
            bool enabled = enableMask.IsChecked == true;
            RunLayerEdit(current => current.UpdateMask(activeLayer, layer.Mask, enabled), activeLayer,
                enabled ? "Enabled the layer mask." : "Disabled the layer mask without removing it.");
        };
        editMask.IsCheckedChanged += (_, _) =>
        {
            if (!updatingLayers) SetBusy(busy);
        };
        applyLayer.Click += (_, _) =>
        {
            if (layerOpacity.Value is not { } opacity) return;
            RunLayerEdit(current => current.Update(activeLayer, current[activeLayer] with
            {
                Visible = layerVisible.IsChecked == true,
                Opacity = (ushort)Math.Round(opacity * 65535 / 100),
                Mode = layerBlend.SelectedItem is HighDepthProject.Blend blend ? blend : HighDepthProject.Blend.Normal,
            }), activeLayer, "Applied layer settings.");
        };
        horizontal.Click += async (_, _) => await Transform(image => image.Mirror(horizontal: true));
        vertical.Click += async (_, _) => await Transform(image => image.Mirror(horizontal: false));
        rotate.Click += async (_, _) => await Transform(image => image.RotateClockwise());
        applyLevels.Click += async (_, _) => await ApplyLevels();
        applyBlur.Click += async (_, _) =>
        {
            if (project is not { } current || blurRadius.Value is not { } radius) return;
            var selected = activeSelection;
            await Edit(image => image.WithGaussianBlur((int)radius, current.LinearLight,
                selected == null ? null : selected.GetCoverage), "Blurring completed at 16-bit precision.", supportsSelection: true);
        };
        undo.Click += (_, _) => StepHistory(undoing: true);
        redo.Click += (_, _) => StepHistory(undoing: false);
        mode.SelectionChanged += (_, _) => SetBusy(busy);
        SetBusy(false);
    }

    internal event EventHandler? StateChanged;
    internal string DisplayName => inputName;
    internal HighDepthProject? CurrentProject => project;
    internal string InspectedValues => values.Text ?? "";
    internal bool IsBusy => busy || HasActiveStroke || HasPrecisionSelectionGesture || HasGradientGesture || confirmingReplacement;
    internal bool IsDisposed => closed;
    internal bool CanUndo => !closed && !IsBusy && undoHistory.Count > 0;
    internal bool CanRedo => !closed && !IsBusy && redoHistory.Count > 0;
    internal bool HasUnsavedChanges => project != null && !ReferenceEquals(project.Revision, savedRevision);
    internal bool NeedsOwnerCloseCheck => !closed && (IsBusy || HasUnsavedChanges);

    internal void FinishActiveStroke()
    {
        CancelPrecisionWandSearch();
        CancelPrecisionGradientGesture();
        CancelPrecisionPolygonDraft();
        CancelPrecisionSelectionGesture();
        EndStroke();
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        liveBackdrop = null;
        AbandonPrecisionWandSearch();
        CancelPrecisionIccConversion(invalidate: true);
        CancelPrecisionGradientGesture();
        CancelPrecisionPolygonDraft();
        CancelPrecisionSelectionGesture();
        var oldPointer = strokePointer;
        strokePointer = null;
        stroke = null;
        maskStroke = null;
        smudgeStroke = null;
        oldPointer?.Capture(null);
        preview.Source = null;
        bitmap?.Dispose();
        bitmap = null;
        project = null;
        savedRevision = null;
        saveTarget = null;
        undoHistory.Clear();
        redoHistory.Clear();
        StateChanged = null;
    }

    internal void SetImage(HighDepthPng source, string name)
    {
        SetProject(new HighDepthProject(source, LayerName(name)), name);
    }

    internal void SetProject(HighDepthProject source, string name, PrecisionSaveTarget? target = null)
    {
        AbandonPrecisionWandSearch();
        ResetPrecisionSelection();
        ObjectDisposedException.ThrowIf(closed, this);
        CancelPrecisionIccConversion(invalidate: true);
        documentGeneration = new(); // Replacement invalidates old completions, even with the same project object.
        project = source;
        savedRevision = source.Revision;
        saveTarget = target;
        ResetPrecisionViewport();
        activeLayer = source.Count - 1;
        undoHistory.Clear();
        redoHistory.Clear();
        inputName = name;
        ShowLayerSettings(resetMaskEdit: true);
        RebuildPreview();
        SetBusy(false);
    }

    private static string LayerName(string path)
    {
        string name = new(Path.GetFileNameWithoutExtension(path).Where(c => !char.IsControl(c)).Take(160).ToArray());
        return string.IsNullOrWhiteSpace(name) ? "Image" : name;
    }

    private void ShowLayerSettings(bool resetMaskEdit = false)
    {
        updatingLayers = true;
        try
        {
            if (project is not { } current) return;
            layerChooser.ItemsSource = Enumerable.Range(0, current.Count)
                .Select(i => $"{i + 1}. {current[i].Name}" + (current[i].Visible ? "" : " (hidden)")).ToArray();
            layerChooser.SelectedIndex = activeLayer;
            var layer = current[activeLayer];
            layerVisible.IsChecked = layer.Visible;
            clipToBelow.IsChecked = layer.Clipped;
            enableMask.IsChecked = layer.Mask != null && layer.MaskEnabled;
            if (resetMaskEdit || layer.Mask == null || !layer.MaskEnabled || !layer.Visible)
                editMask.IsChecked = false;
            linearLight.IsChecked = current.LinearLight;
            layerBlend.SelectedItem = current[activeLayer].Mode;
            layerOpacity.Value = current[activeLayer].Opacity * 100m / 65535;
        }
        finally { updatingLayers = false; }
    }

    private void MoveLayer(int offset) => RunLayerEdit(current => current.Move(activeLayer, activeLayer + offset),
        activeLayer + offset, "Reordered layers.");

    private void RunLayerEdit(Func<HighDepthProject, HighDepthProject> edit, int index, string message)
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || project is not { } current) return;
        try { CommitEdit(edit(current), index, message); }
        catch (Exception error) when (IsFileError(error)) { status.Text = error.Message; }
    }

    internal void CommitEdit(HighDepthProject changed, int index, string message)
    {
        if (ReferenceEquals(project, changed) && index == activeLayer) return;
        if (project is { } current) undoHistory.Add((current, activeLayer));
        redoHistory.Clear();
        project = changed;
        activeLayer = index;
        TrimHistory();
        ShowLayerSettings();
        RebuildPreview();
        status.Text = message;
        SetBusy(busy);
    }

    internal void InspectPixel(int x, int y)
    {
        if ((stroke?.Image ?? smudgeStroke?.Image ?? Png) is not { } image) return;
        var p = image.Pixel(x, y);
        string rgba = $"({x}, {y})    R {p.R}    G {p.G}    B {p.B}    A {p.A}";
        if (project?[activeLayer] is { Mask: { } mask } layer)
        {
            var sample = maskStroke?.CoverageAt(x, y) ?? (ushort)(ushort.MaxValue - mask.Get(x, y, 0));
            values.Text = $"{rgba}    Mask {sample}" + (layer.MaskEnabled ? "" : " (disabled)");
        }
        else values.Text = rgba;
    }

    private async void PreviewPressed(object? sender, PointerPressedEventArgs e)
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || Png is not { } image ||
            !e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) return;
        if (TryBeginPrecisionGradient(e, image)) return;
        if (await TryBeginPrecisionPolygonAsync(e, image) || await TryBeginPrecisionWandAsync(e, image) ||
            await TryBeginPrecisionBucketFillAsync(e, image)) return;
        if (!EditingMask && TryBeginPrecisionSelection(e, image)) { SetBusy(busy); return; }
        if (HasPrecisionSelectionGesture || !TryCanvasPoint(e, image, out Point point)) return;
        if (!EditingMask && mode.SelectedIndex <= 0)
        {
            InspectPixel((int)point.X, (int)point.Y);
            return;
        }
        if (project?[activeLayer].Visible != true)
        {
            status.Text = "Show the selected layer before painting or erasing it.";
            return;
        }
        bool erase = mode.SelectedIndex == 2;
        (ushort R, ushort G, ushort B) color = default;
        if (!EditingMask && !erase && !SmudgeModeActive && !TryReadColor(ink.Text, out color))
        {
            status.Text = "Use a 12-digit color, with four hex digits for each RGB channel.";
            return;
        }
        if (diameter.Value is not { } width || strength.Value is not { } alpha || alpha <= 0) return;
        try
        {
            ushort opacity = (ushort)Math.Round(alpha * 65535 / 100);
            if (EditingMask && project?[activeLayer].Mask is { } mask)
                maskStroke = new PrecisionMaskStroke(mask, (ushort)(maskValue.Value ?? 0), opacity, (double)width, activeSelection);
            else if (SmudgeModeActive)
            {
                if (!BeginSmudge(image, opacity, (double)width)) return;
            }
            else
                stroke = new HighDepthPng.PaintStroke(image, color, opacity, (double)width, erase, selection: activeSelection, style: MakePaintStrokeStyle());
            strokePointer = e.Pointer;
            StartBrushPressure(e);
            lastStrokePoint = point;
            e.Pointer.Capture(preview);
            DrawActiveSegment(point, point);
            RebuildPreview();
            InspectPixel((int)point.X, (int)point.Y);
            previewUpdated = Stopwatch.GetTimestamp();
            SetBusy(false);
            e.Handled = true;
        }
        catch (ArgumentException error) { status.Text = error.Message; }
    }

    private void PreviewMoved(object? sender, PointerEventArgs e)
    {
        if (TryMovePrecisionGradient(e) || TryMovePrecisionSelection(e) || TryMovePrecisionPolygon(e)) return;
        if (!e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) return;
        if (ReferenceEquals(strokePointer, e.Pointer))
        {
            ContinueStroke(e);
            e.Handled = true;
        }
        else if (!busy && !HasActiveStroke && mode.SelectedIndex == 0 && Png is { } image &&
            TryCanvasPoint(e, image, out Point point))
            InspectPixel((int)point.X, (int)point.Y);
    }

    private void DrawActiveSegment(Point from, Point to, float? sampledPressure = null)
    {
        if (maskStroke is { } editingMask)
            editingMask.DrawSegment(from.X, from.Y, to.X, to.Y);
        else if (smudgeStroke is { } smudge)
            smudge.AddSample(to.X, to.Y);
        else if (stroke is { } active)
        {
            if (strokePressure.Enabled) DrawPressureSegment(active, from, to, sampledPressure ?? lastPressure);
            else active.DrawSegment(from.X, from.Y, to.X, to.Y);
        }
    }

    private void ContinueStroke(PointerEventArgs e, bool isRelease = false)
    {
        if (!HasActiveStroke || Png is not { } image || !TryCanvasPoint(e, image, out Point point)) return;
        if ((strokePressure.Enabled || smudgeStroke != null) && !isRelease)
        {
            // Avalonia includes the current point after older coalesced
            // points. Preserve those samples for both opacity and geometry.
            foreach (var sample in e.GetIntermediatePoints(preview))
            {
                Point position = CanvasPointAt(sample.Position, image);
                DrawActiveSegment(lastStrokePoint, position, sample.Properties.Pressure);
                lastStrokePoint = position;
            }
        }
        else
        {
            // Some pen drivers report pressure zero on release. Finish the
            // remaining final segment at the last observed drawing pressure.
            DrawActiveSegment(lastStrokePoint, point);
            lastStrokePoint = point;
        }
        if (Stopwatch.GetElapsedTime(previewUpdated).TotalMilliseconds >= 36)
        {
            RebuildPreview();
            InspectPixel(Math.Clamp((int)point.X, 0, image.Width - 1),
                Math.Clamp((int)point.Y, 0, image.Height - 1));
            previewUpdated = Stopwatch.GetTimestamp();
        }
    }

    private void EndStroke()
    {
        if (!HasActiveStroke) return;
        var active = stroke;
        var activeMask = maskStroke;
        var activeSmudge = smudgeStroke;
        var pointer = strokePointer;
        stroke = null;
        maskStroke = null;
        smudgeStroke = null;
        strokePointer = null;
        pointer?.Capture(null);
        activeSmudge?.Finish();
        if (activeMask?.Changed == true)
        {
            CommitEdit(project!.UpdateMask(activeLayer, activeMask.Freeze(), enabled: true), activeLayer,
                "Edited only the 16-bit mask. The original pixels are unchanged.");
        }
        else if (active?.Changed == true)
        {
            CommitEdit(project!.ReplaceImage(activeLayer, active.Image), activeLayer,
                "Edited 16-bit samples. Save a project or export a PNG to keep the result.");
        }
        else if (activeSmudge?.Changed == true)
        {
            CommitEdit(project!.ReplaceImage(activeLayer, activeSmudge.Image), activeLayer,
                "Smudged visible 16-bit pigment on the active layer.");
        }
        else RebuildPreview();
        if (Png is { } image)
            InspectPixel(Math.Clamp((int)lastStrokePoint.X, 0, image.Width - 1),
                Math.Clamp((int)lastStrokePoint.Y, 0, image.Height - 1));
        SetBusy(false);
    }

    private bool TryCanvasPoint(PointerEventArgs e, HighDepthPng image, out Point canvas)
    {
        canvas = default;
        if (preview.Bounds.Width <= 0 || preview.Bounds.Height <= 0) return false;
        canvas = CanvasPointAt(e.GetPosition(preview), image);
        return true;
    }

    private Point CanvasPointAt(Point p, HighDepthPng image)
    {
        // The captured stroke can leave the image. Give the capsule room to clip at its edges.
        double pad = !HasActiveStroke ? 0 : 128;
        return new Point(Math.Clamp(p.X * image.Width / preview.Bounds.Width, -pad, image.Width - 0.01 + pad),
            Math.Clamp(p.Y * image.Height / preview.Bounds.Height, -pad, image.Height - 0.01 + pad));
    }

    private static bool TryReadColor(string? text, out (ushort R, ushort G, ushort B) color)
    {
        color = default;
        var hex = text.AsSpan().Trim();
        if (hex.Length > 0 && hex[0] == '#') hex = hex[1..];
        if (hex.Length != 12 || !ushort.TryParse(hex[..4], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort r)
            || !ushort.TryParse(hex.Slice(4, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort g)
            || !ushort.TryParse(hex[8..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort b)) return false;
        color = (r, g, b);
        return true;
    }

    private async Task<bool> CanReplaceProject()
    {
        if (closed || confirmingReplacement) return false;
        if (!HasUnsavedChanges) return true;
        confirmingReplacement = true;
        SetBusy(busy);
        try
        {
            var choice = await Dialogs.ConfirmSave(owner, inputName);
            if (closed) return false;
            if (choice == SaveDecision.Discard) return true;
            if (choice != SaveDecision.Save) return false;
            return await SaveProjectAsync();
        }
        finally
        {
            confirmingReplacement = false;
            if (!closed) SetBusy(busy);
        }
    }

    internal Task<bool> ConfirmOwnerCloseAsync() =>
        closed ? Task.FromResult(true) : IsBusy ? Task.FromResult(false) : CanReplaceProject();

    internal static HighDepthProject ReadProjectPath(string path)
    {
        if (path.EndsWith(".psb", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("16-bit PSB is not supported. Use a flattened 16-bit RGB PSD v1 with raw or RLE compression, or a 16-bit PNG.");
        if (path.EndsWith(".psd", StringComparison.OrdinalIgnoreCase))
        {
            using var input = File.OpenRead(path);
            return new HighDepthProject(HighDepthPng.ReadFlattenedRgb16Psd(input), LayerName(path));
        }
        if (!path.EndsWith(".gmp16", StringComparison.OrdinalIgnoreCase))
            return new HighDepthProject(HighDepthPng.Load(path), LayerName(path));
        using var projectInput = File.OpenRead(path);
        return HighDepthProject.Read(projectInput);
    }

    internal static (HighDepthProject Project, PrecisionSaveTarget? Target) OpenProjectPath(string path)
    {
        if (path.EndsWith(".gmp16", StringComparison.OrdinalIgnoreCase))
            return PrecisionSaveTarget.Open(path);
        return (ReadProjectPath(path), null);
    }

    internal async Task CreateCanvasAsync()
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || !await CanReplaceProject() || closed) return;
        SetBusy(true);
        try
        {
            if (await Dialogs.SizePicker(owner, "New transparent 16-bit canvas", 960, 640, HighDepthPng.MaxSide) is not { } size || closed)
                return;
            var image = await Task.Run(() => HighDepthPng.Blank(size.Width, size.Height));
            if (!closed)
            {
                SetProject(new HighDepthProject(image, "Layer 1"), "Untitled");
                savedRevision = null;
                status.Text = "Created a transparent 16-bit canvas.";
            }
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    internal async Task OpenFileAsync()
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || !await CanReplaceProject() || closed) return;
        SetBusy(true);
        try
        {
            var options = new FilePickerOpenOptions { Title = "Open a precision image or project", AllowMultiple = false,
                FileTypeFilter = new[] { PngType, PsdInputType, ProjectType } };
            var files = await owner.StorageProvider.OpenFilePickerAsync(options);
            if (files.Count == 0 || closed) return;
            using var file = files[0];
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose an image or project saved on this computer.");
            var (loaded, target) = await Task.Run(() => OpenProjectPath(path));
            if (closed) return;
            SetProject(loaded, Path.GetFileName(path), target);
            status.Text = "Opened without converting the stored samples.";
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    internal async Task SavePngCopyAsync()
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || project is not { } current) return;
        var generation = documentGeneration;
        SetBusy(true);
        try
        {
            using var pictures = await MainWindow.GetLinuxImageSaveFolderAsync(owner.StorageProvider);
            if (!IsCurrentDocument(generation)) return;
            var options = new FilePickerSaveOptions
            {
                SuggestedStartLocation = pictures,
                Title = "Save 16-bit PNG copy", SuggestedFileName = Path.GetFileNameWithoutExtension(inputName) + "-16bit",
                DefaultExtension = "png", FileTypeChoices = new[] { PngType }, ShowOverwritePrompt = false,
            };
            using var file = await owner.StorageProvider.SaveFilePickerAsync(options);
            if (file == null || !IsCurrentDocument(generation)) return;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".png";
            if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a file ending in .png.");
            if (File.Exists(path)) throw new IOException("That file already exists. Choose a new name; this tool never overwrites files.");
            await Task.Run(() => current.Composite().SaveNewFile(path));
            if (IsCurrentDocument(generation)) status.Text = "Saved 16-bit PNG copy: " + Path.GetFileName(path);
        }
        catch (Exception error) when (IsFileError(error)) { if (IsCurrentDocument(generation)) status.Text = error.Message; }
        finally { if (IsCurrentDocument(generation)) SetBusy(false); }
    }

    private async Task AddLayer()
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || project is not { } current) return;
        SetBusy(true);
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = "Import equal-size 16-bit PNG as layer", AllowMultiple = false, FileTypeFilter = new[] { PngType } });
            if (files.Count == 0 || closed) return;
            using var file = files[0];
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a PNG saved on this computer.");
            var result = await Task.Run(() => current.Add(HighDepthPng.Load(path), LayerName(path)));
            if (!closed) CommitEdit(result, result.Count - 1, "Added a 16-bit layer.");
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private bool IsCurrentDocument(object generation) => !closed && ReferenceEquals(documentGeneration, generation);

    internal Task<bool> SaveProjectAsync(bool saveAs = false) => SaveProjectAsync(saveAs, PickProjectPathAsync);

    internal Task<bool> SaveProjectAsync(bool saveAs, Func<Task<string?>> choosePath) =>
        SaveProjectAsync(saveAs, choosePath,
            static (revision, path, previous) => Task.Run<PrecisionSaveTarget?>(() => PrecisionSaveTarget.Save(revision, path, previous)));

    // Keep the savepoint tests able to delay or reject the writer.
    internal Task<bool> SaveProjectAsync(Func<Task<string?>> choosePath, Func<HighDepthProject, string, Task> write) =>
        SaveProjectAsync(true, choosePath, async (revision, path, _) => { await write(revision, path); return null; });

    private async Task<string?> PickProjectPathAsync()
    {
        using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save a new 16-bit layered project", SuggestedFileName = Path.GetFileNameWithoutExtension(inputName),
            DefaultExtension = "gmp16", FileTypeChoices = new[] { ProjectType }, ShowOverwritePrompt = false,
        });
        return file == null ? null : file.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
    }

    private async Task<bool> SaveProjectAsync(bool saveAs, Func<Task<string?>> choosePath,
        Func<HighDepthProject, string, PrecisionSaveTarget?, Task<PrecisionSaveTarget?>> write)
    {
        if (closed || busy || HasActiveStroke || HasPrecisionSelectionGesture || project is not { } current) return false;
        var generation = documentGeneration;
        SetBusy(true);
        try
        {
            var previous = saveAs ? null : saveTarget;
            string? path = previous?.Path ?? await choosePath();
            if (path == null || !IsCurrentDocument(generation)) return false;
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".gmp16";
            if (!path.EndsWith(".gmp16", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a file ending in .gmp16.");
            if (previous == null && File.Exists(path)) throw new IOException("That file exists. Choose a new name.");
            var written = await write(current, path, previous);
            if (!IsCurrentDocument(generation)) return false;
            saveTarget = written;
            savedRevision = current.Revision;
            inputName = Path.GetFileName(path);
            status.Text = HasUnsavedChanges ? "Saved " + inputName + ". Newer edits are still unsaved."
                : "Saved layered project: " + inputName;
            // A close/replacement prompt may only proceed when the active revision was saved.
            return !HasUnsavedChanges;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception error) when (IsFileError(error))
        {
            if (IsCurrentDocument(generation)) status.Text = error.Message;
            return false;
        }
        finally { if (IsCurrentDocument(generation)) SetBusy(false); }
    }

    private static NumericUpDown Number(string name, decimal min, decimal max, decimal value, decimal increment, string format)
    {
        var field = new NumericUpDown { Minimum = min, Maximum = max, Value = value, Increment = increment,
            FormatString = format, MinWidth = 98 };
        AutomationProperties.SetName(field, name);
        return field;
    }

    private static StackPanel Labeled(string name, Control control) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 4,
        Children = { new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }, control },
    };

    private async Task Transform(Action<HighDepthPng> operation)
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || EditingMask || project is not { } current) return;
        int index = activeLayer;
        SetBusy(true);
        try
        {
            var result = await Task.Run(() => current.TransformCanvas(operation));
            if (!closed && ReferenceEquals(project, current))
            {
                ResetPrecisionSelection();
                CommitEdit(result, index, "Transformed the canvas, layers, and masks without resampling.");
            }
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    internal Task ApplyLevels()
    {
        if (black.Value is not { } low || white.Value is not { } high || gamma.Value is not { } mid || low >= high)
        {
            status.Text = "Enter a black point below the white point and a valid gamma.";
            return Task.CompletedTask;
        }
        var selected = activeSelection;
        return Edit(image => image.WithLevels((ushort)low, (ushort)high, (double)mid,
            selected == null ? null : selected.GetCoverage), "Adjusted Levels in 16-bit sample space.", supportsSelection: true);
    }

    private async Task Edit(Func<HighDepthPng, HighDepthPng> operation, string message, bool supportsSelection = false)
    {
        if (closed || IsBusy || EditingMask || (!supportsSelection && activeSelection != null)
            || project is not { } current || Png is not { } image) return;
        int layerIndex = activeLayer;
        SetBusy(true);
        try
        {
            var result = await Task.Run(() => operation(image));
            if (closed || !ReferenceEquals(project, current)) return;
            if (ReferenceEquals(image, result)) { status.Text = "No samples changed."; return; }
            CommitEdit(current.ReplaceImage(layerIndex, result), layerIndex, message);
        }
        catch (Exception error) when (IsFileError(error)) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    internal void StepHistory(bool undoing)
    {
        if (busy || HasActiveStroke || HasPrecisionSelectionGesture || project is not { } current) return;
        var from = undoing ? undoHistory : redoHistory;
        var to = undoing ? redoHistory : undoHistory;
        if (from.Count == 0) return;
        to.Add((current, activeLayer));
        int previousLayer = activeLayer;
        (project, activeLayer) = from[^1];
        from.RemoveAt(from.Count - 1);
        ShowLayerSettings(resetMaskEdit: previousLayer != activeLayer);
        RebuildPreview();
        SetBusy(false);
        status.Text = undoing ? "Undid last edit." : "Redid last edit.";
    }

    private void TrimHistory()
    {
        if (undoHistory.Count > MaxHistorySteps) undoHistory.RemoveAt(0);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        long bytes = project?.CountNewTileBytes(seen) ?? 0;
        // Prefer recent revisions. Once they exceed the budget, drop all older states
        // rather than skipping a revision and making Undo jump across it.
        for (int i = undoHistory.Count - 1; i >= 0; i--)
        {
            bytes += undoHistory[i].Project.CountNewTileBytes(seen);
            if (bytes <= MaxHistoryPixelBytes) continue;
            undoHistory.RemoveRange(0, i + 1);
            break;
        }
    }

    private void RebuildPreview()
    {
        var liveRevision = stroke?.Image ?? smudgeStroke?.Image;
        if (project is not { } current || (liveRevision ?? Png) is not { } image) return;
        var liveMask = maskStroke?.Freeze();
        var previewLayers = current.PreviewLayers(activeLayer, liveRevision, liveMask);
        double scale = Math.Min(1, Math.Min((double)PrecisionStrokeBackdrop.MaxWidth / image.Width, (double)PrecisionStrokeBackdrop.MaxHeight / image.Height));
        int width = Math.Max(1, (int)Math.Round(image.Width * scale));
        int height = Math.Max(1, (int)Math.Round(image.Height * scale));
        bool canReuseBackdrop = (liveRevision != null || liveMask != null) &&
            PrecisionStrokeBackdrop.CanReuse(current, activeLayer);
        if (!canReuseBackdrop) liveBackdrop = null;
        else if (liveBackdrop == null || !liveBackdrop.Matches(current, width, height))
            liveBackdrop = new PrecisionStrokeBackdrop(current, width, height);

        var next = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var buffer = next.Lock())
        {
            var scanline = new int[width];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int sx = x * image.Width / width, sy = y * image.Height / height;
                    var p = previewLayers.Length == 1 && previewLayers[0].Visible && previewLayers[0].Opacity == ushort.MaxValue
                        && !previewLayers[0].Clipped && (previewLayers[0].Mask == null || !previewLayers[0].MaskEnabled)
                        ? image.Pixel(sx, sy)
                        : liveBackdrop is { } backdrop
                            ? backdrop.Pixel(x, y, sx, sy, previewLayers.AsSpan(activeLayer))
                            : HighDepthPng.CompositeAt(previewLayers, sx, sy, current.LinearLight);
                    // Only the preview is converted. Its pixels cannot feed back into the image.
                    scanline[x] = ((p.A >> 8) << 24) | ((p.R >> 8) << 16) | ((p.G >> 8) << 8) | (p.B >> 8);
                }
                Marshal.Copy(scanline, 0, IntPtr.Add(buffer.Address, y * buffer.RowBytes), width);
            }
        }
        liveBackdrop?.FinishFirstFrame();
        UpdatePrecisionViewportGeometry();
        preview.Source = next;
        bitmap?.Dispose();
        bitmap = next;
        details.Text = $"{inputName}   ·   {image.Width} × {image.Height}   ·   {image.Channels}, 16 bits/channel   ·   Inspecting {current[activeLayer].Name}"
            + (image.HasProfile ? "   ·   Embedded ICC profile retained" : "");
        InspectPixel(0, 0);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        newCanvas.IsEnabled = open.IsEnabled = !closed && !IsBusy;
        bool ready = open.IsEnabled && Png != null;
        RefreshPrecisionIccConversion(ready);
        var layer = project?[activeLayer];
        bool hasMask = layer?.Mask != null;
        bool pixelControls = ready && !EditingMask;
        save.IsEnabled = saveProject.IsEnabled = layerAdd.IsEnabled = layerBlank.IsEnabled = ready;
        applyLevels.IsEnabled = applyBlur.IsEnabled = blurRadius.IsEnabled = pixelControls;
        precisionPointAdjustments.IsEnabled = pixelControls;
        RefreshPrecisionFilterPreviews(pixelControls);
        horizontal.IsEnabled = vertical.IsEnabled = rotate.IsEnabled = pixelControls;
        addMask.IsEnabled = ready && !hasMask;
        removeMask.IsEnabled = enableMask.IsEnabled = ready && hasMask;
        editMask.IsEnabled = ready && hasMask && layer is { MaskEnabled: true, Visible: true };
        maskValue.IsEnabled = ready && EditingMask;
        layerChooser.IsEnabled = applyLayer.IsEnabled = layerVisible.IsEnabled = layerOpacity.IsEnabled = layerBlend.IsEnabled = clipToBelow.IsEnabled = ready;
        layerUp.IsEnabled = ready && activeLayer + 1 < project!.Count;
        layerDown.IsEnabled = ready && activeLayer > 0;
        layerRemove.IsEnabled = ready && project!.Count > 1;
        linearLight.IsEnabled = ready && project!.CanUseLinearLight;
        black.IsEnabled = white.IsEnabled = gamma.IsEnabled = mode.IsEnabled = pixelControls;
        diameter.IsEnabled = strength.IsEnabled = ready && !IsPrecisionSelectionMode &&
            (EditingMask || mode.SelectedIndex is 1 or 2 || SmudgeModeActive);
        ink.IsEnabled = pixelControls && (mode.SelectedIndex == 1 || BucketFillModeActive);
        paintStyleControls.IsEnabled = pixelControls && mode.SelectedItem is ("Paint" or "Erase" or SmudgeMode);
        RefreshSmudgeControls(pixelControls);
        undo.IsEnabled = ready && undoHistory.Count > 0;
        redo.IsEnabled = ready && redoHistory.Count > 0;
        RefreshPrecisionSelectionTools();
        RefreshPrecisionPolygonControls();
        RefreshPrecisionWandControls();
        RefreshPrecisionBucketControls();
        RefreshPrecisionViewportTools();
        if (gradientControls is { } gradient)
        {
            gradient.IsVisible = GradientModeActive && Png != null && !EditingMask;
            gradient.IsEnabled = ready;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or ArgumentException or NotSupportedException;
}
