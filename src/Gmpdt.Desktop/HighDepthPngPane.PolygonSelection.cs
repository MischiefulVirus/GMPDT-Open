// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

internal sealed partial class HighDepthPngPane
{
    private const string PolygonSelectionMode = "Select polygon";
    private readonly List<Point> polygonVertices = new();
    private HighDepthProject? polygonBasis;
    private int polygonActiveLayer;
    private SelMode polygonOperation;
    private PolygonSelectionGuide? polygonGuide;
    private StackPanel? polygonControls;
    private Button? finishPolygon, cancelPolygon;
    private TextBlock? polygonStatus;

    private bool PolygonSelectionModeActive => Equals(mode.SelectedItem, PolygonSelectionMode);
    private bool HasPrecisionPolygonDraft => polygonVertices.Count > 0;

    private Control CreatePrecisionPolygonControls()
    {
        finishPolygon = new Button { Content = "Finish Polygon" };
        cancelPolygon = new Button { Content = "Cancel Polygon" };
        polygonStatus = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(finishPolygon, "Precision finish polygon");
        AutomationProperties.SetName(cancelPolygon, "Precision cancel polygon");
        AutomationProperties.SetName(polygonStatus, "Precision polygon status");
        finishPolygon.Click += async (_, _) => await CommitPrecisionPolygonAsync();
        cancelPolygon.Click += (_, _) => CancelPrecisionPolygonDraft();
        polygonControls = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { finishPolygon, cancelPolygon, polygonStatus },
            IsVisible = false,
        };
        AddHandler(InputElement.KeyDownEvent, OnPrecisionPolygonKeyDown, RoutingStrategies.Tunnel);
        ToolTip.SetTip(polygonControls, "Click corners. Enter or double-click closes the polygon. Esc cancels. Shift adds; Alt subtracts; Shift+Alt intersects.");
        RefreshPrecisionPolygonControls();
        return polygonControls;
    }

    private Control CreatePrecisionPolygonGuide() =>
        polygonGuide = new PolygonSelectionGuide { IsHitTestVisible = false };

    private async void OnPrecisionPolygonKeyDown(object? sender, KeyEventArgs e)
    {
        if (!HasPrecisionPolygonDraft || e.KeyModifiers != KeyModifiers.None || e.Source is TextBox) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelPrecisionPolygonDraft();
        }
        else if (e.Key == Key.Enter && polygonVertices.Count >= 3)
        {
            e.Handled = true;
            await CommitPrecisionPolygonAsync();
        }
    }

    private async Task<bool> TryBeginPrecisionPolygonAsync(PointerPressedEventArgs e, HighDepthPng image)
    {
        if (!PolygonSelectionModeActive || EditingMask) return false;
        e.Handled = true;
        if (closed || IsBusy || preview.Bounds.Width <= 0 || preview.Bounds.Height <= 0) return true;
        if (!ReferenceEquals(project, polygonBasis) || activeLayer != polygonActiveLayer)
            CancelPrecisionPolygonDraft();
        if (!HasPrecisionPolygonDraft)
        {
            polygonBasis = project;
            polygonActiveLayer = activeLayer;
            polygonOperation = ((e.KeyModifiers & KeyModifiers.Shift) != 0, (e.KeyModifiers & KeyModifiers.Alt) != 0) switch
            {
                (true, true) => SelMode.Intersect,
                (true, false) => SelMode.Add,
                (false, true) => SelMode.Subtract,
                _ => SelMode.Replace,
            };
        }
        Focus();
        e.PreventGestureRecognition();
        Point point = PrecisionSelectionPoint(e, image);
        if (polygonVertices.Count == 0 || polygonVertices[^1] != point)
        {
            if (polygonVertices.Count >= PrecisionSelection.MaxPolygonVertices)
            {
                status.Text = "The polygon has reached the vertex limit. Finish it or cancel.";
                return true;
            }
            polygonVertices.Add(point);
        }
        polygonGuide?.Show(polygonVertices, null, image.Width, image.Height);
        RefreshPrecisionPolygonControls();
        if (e.ClickCount > 1 && polygonVertices.Count >= 3) await CommitPrecisionPolygonAsync();
        return true;
    }

    private bool TryMovePrecisionPolygon(PointerEventArgs e)
    {
        if (!PolygonSelectionModeActive || !HasPrecisionPolygonDraft ||
            busy || Png is not { } image || preview.Bounds.Width <= 0 || preview.Bounds.Height <= 0) return false;
        polygonGuide?.Show(polygonVertices, PrecisionSelectionPoint(e, image), image.Width, image.Height);
        e.Handled = true;
        return true;
    }

    private async Task CommitPrecisionPolygonAsync()
    {
        if (closed || IsBusy || !PolygonSelectionModeActive || EditingMask || polygonVertices.Count < 3 ||
            !ReferenceEquals(project, polygonBasis) || activeLayer != polygonActiveLayer || Png is not { } image) return;

        var basis = project;
        var prior = activeSelection;
        var vertices = polygonVertices.Select(point => (point.X, point.Y)).ToArray();
        SelMode operation = polygonOperation;
        int width = image.Width, height = image.Height;
        CancelPrecisionPolygonDraft();
        SetBusy(true);
        try
        {
            var result = await Task.Run(() =>
            {
                var polygon = PrecisionSelection.Polygon(width, height, vertices);
                if (polygon.IsEmpty) return (PrecisionSelection?)null;
                return operation == SelMode.Replace ? polygon : PrecisionSelection.Combine(prior, polygon, operation);
            });
            if (closed || !ReferenceEquals(project, basis)) return;
            if (result == null) { status.Text = "The polygon did not enclose any pixels."; return; }
            SetPrecisionSelection(result, width, height);
            status.Text = "Updated the precision selection.";
        }
        catch (ArgumentException error) { if (!closed) status.Text = error.Message; }
        finally { if (!closed) SetBusy(false); }
    }

    private void CancelPrecisionPolygonDraft()
    {
        if (!HasPrecisionPolygonDraft && polygonBasis == null) return;
        polygonBasis = null;
        polygonVertices.Clear();
        polygonGuide?.Show(polygonVertices, null, 0, 0);
        RefreshPrecisionPolygonControls();
    }

    private void RefreshPrecisionPolygonControls()
    {
        if (polygonControls == null) return;
        bool show = !closed && PolygonSelectionModeActive && Png != null && !EditingMask;
        if (HasPrecisionPolygonDraft &&
            (!show || !ReferenceEquals(project, polygonBasis) || activeLayer != polygonActiveLayer))
            CancelPrecisionPolygonDraft();
        polygonControls.IsVisible = show;
        finishPolygon!.IsEnabled = show && !IsBusy && polygonVertices.Count >= 3;
        cancelPolygon!.IsEnabled = show && HasPrecisionPolygonDraft;
        polygonStatus!.Text = HasPrecisionPolygonDraft
            ? $"{polygonVertices.Count} vertices"
            : "Click corners; Enter closes";
    }

    private sealed class PolygonSelectionGuide : Control
    {
        private static readonly IPen Shadow = new Pen(Brushes.Black, 3);
        private static readonly IPen Line = new Pen(new SolidColorBrush(Color.FromRgb(156, 224, 255)), 1);
        private Point[] corners = Array.Empty<Point>();
        private Point? hover;
        private int width, height;

        internal void Show(List<Point> vertices, Point? next, int canvasWidth, int canvasHeight)
        {
            // Pending vertices are copied only when their count changes. Hover
            // moves just update the last guide segment.
            if (corners.Length != vertices.Count) corners = vertices.ToArray();
            hover = next;
            (width, height) = (canvasWidth, canvasHeight);
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            if (corners.Length == 0 || width <= 0 || height <= 0) return;
            Point Display(Point p) => new(p.X * Bounds.Width / width, p.Y * Bounds.Height / height);
            void Edge(Point a, Point b)
            {
                context.DrawLine(Shadow, a, b);
                context.DrawLine(Line, a, b);
            }
            Point previous = Display(corners[0]);
            context.DrawEllipse(Brushes.White, Shadow, previous, 2, 2);
            for (int i = 1; i < corners.Length; i++)
            {
                Point next = Display(corners[i]);
                Edge(previous, next);
                context.DrawEllipse(Brushes.White, Shadow, next, 2, 2);
                previous = next;
            }
            if (hover is { } candidate) Edge(previous, Display(candidate));
        }
    }
}
