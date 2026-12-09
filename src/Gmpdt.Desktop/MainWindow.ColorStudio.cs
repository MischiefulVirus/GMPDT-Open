// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SColor = System.Drawing.Color;

namespace PaintClone;

public sealed partial class MainWindow
{
    private readonly List<int> recentStudioColors = new();
    private const int RecentStudioColorLimit = 24;
    private Window colorStudio;
    private WrapPanel recentStudioSwatches;
    private Border colorStudioPreview;
    private TextBlock colorStudioHex;
    private int? lastStudioColor;

    internal IReadOnlyList<int> RecentStudioColors => recentStudioColors.ToArray();

    private void InitializeColorStudio()
    {
        var menu = this.GetLogicalDescendants().OfType<MenuItem>()
            .FirstOrDefault(item => Equals(item.Header, "_View"));
        if (menu == null) return;
        var item = new MenuItem { Header = "_Color Studio…" };
        AutomationProperties.SetName(item, "Color Studio");
        item.Click += (_, _) => ShowColorStudio();
        menu.Items.Add(item);
    }

    private void RecordStudioColor()
    {
        int argb = primary.ToArgb();
        if (lastStudioColor != argb)
        {
            recentStudioColors.Remove(argb);
            recentStudioColors.Insert(0, argb);
            if (recentStudioColors.Count > RecentStudioColorLimit) recentStudioColors.RemoveAt(RecentStudioColorLimit);
            lastStudioColor = argb;
            RebuildRecentStudioSwatches();
        }
        if (colorStudioPreview != null) colorStudioPreview.Background = ToBrush(primary);
        if (colorStudioHex != null) colorStudioHex.Text = FormatStudioColor(argb);
    }

    internal void SetStudioColor(int argb)
    {
        primary = SColor.FromArgb(argb);
        UpdateSwatches();
    }

    internal void ClearRecentStudioColors()
    {
        recentStudioColors.Clear();
        RebuildRecentStudioSwatches();
    }

    internal bool RemoveRecentStudioColor(int argb)
    {
        if (!recentStudioColors.Remove(argb)) return false;
        RebuildRecentStudioSwatches();
        return true;
    }

    private static string FormatStudioColor(int argb) =>
        (argb >>> 24) == 255 ? string.Create(CultureInfo.InvariantCulture, $"#{argb & 0xFFFFFF:X6}")
            : string.Create(CultureInfo.InvariantCulture, $"#{(uint)argb:X8}");

    internal void ShowColorStudio()
    {
        if (windowClosed) return;
        if (colorStudio != null) { colorStudio.Activate(); return; }
        var hue = new Slider { Minimum = 0, Maximum = 360, Value = primary.GetHue() };
        AutomationProperties.SetName(hue, "Hue");
        var triangle = new HsvTriangle { Width = 238, Height = 204, Hue = hue.Value,
            HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(triangle, "Saturation and value triangle");
        hue.ValueChanged += (_, e) => triangle.Hue = e.NewValue;
        triangle.ColorPicked += c => SetStudioColor(c);
        colorStudioPreview = new Border { Width = 37, Height = 26, BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1) };
        colorStudioHex = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var current = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { colorStudioPreview, colorStudioHex } };
        recentStudioSwatches = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        var clear = new Button { Content = "Clear history" };
        clear.Click += (_, _) => ClearRecentStudioColors();
        var content = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(14),
            Children =
            {
                new TextBlock { Text = "Hue" }, hue, triangle, current,
                new TextBlock { Text = "Recent colors (right-click to remove)" }, recentStudioSwatches, clear,
            },
        };
        var window = new Window { Title = "Color Studio", Width = 330, Height = 451,
            MinWidth = 300, MinHeight = 395, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = content } };
        colorStudio = window;
        window.Closed += (_, _) =>
        {
            triangle.DisposeImage();
            colorStudio = null;
            recentStudioSwatches = null;
            colorStudioPreview = null;
            colorStudioHex = null;
        };
        RecordStudioColor();
        RebuildRecentStudioSwatches();
        window.Show(this);
    }

    private void RebuildRecentStudioSwatches()
    {
        if (recentStudioSwatches == null) return;
        recentStudioSwatches.Children.Clear();
        foreach (int argb in recentStudioColors)
        {
            var color = SColor.FromArgb(argb);
            var chip = new Button { Width = 28, Height = 25, Padding = new Thickness(1),
                Content = new Border { Width = 22, Height = 19, Background = ToBrush(color) } };
            string name = FormatStudioColor(argb);
            ToolTip.SetTip(chip, name);
            AutomationProperties.SetName(chip, name);
            chip.Click += (_, _) => SetStudioColor(argb);
            chip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(chip).Properties.IsRightButtonPressed) return;
                RemoveRecentStudioColor(argb);
                e.Handled = true;
            };
            recentStudioSwatches.Children.Add(chip);
        }
    }
}

internal sealed class HsvTriangle : Control
{
    private const int PixelWidth = 238;
    private const int PixelHeight = 204;
    private double hue;
    private WriteableBitmap image;

    internal event Action<int> ColorPicked;
    internal double Hue
    {
        get => hue;
        set
        {
            if (hue == value) return;
            hue = value;
            DisposeImage();
            InvalidateVisual();
        }
    }

    // Top vertex = full hue, lower left = white, lower right = black.
    // Barycentric RGB interpolation gives independent saturation and value.
    internal static bool TryColor(double x, double y, double hue, out int argb)
    {
        double chroma = 1 - y;
        double white = (.5 + y * .5) - x;
        double black = 1 - chroma - white;
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(hue)
            || chroma < -1e-8 || white < -1e-8 || black < -1e-8)
        {
            argb = 0;
            return false;
        }
        SColor tint = SColor.FromArgb(Fx.FromHsl(hue % 360, 1, .5));
        int Mix(byte component) => Math.Clamp((int)Math.Round(white * 255 + chroma * component), 0, 255);
        argb = SColor.FromArgb(255, Mix(tint.R), Mix(tint.G), Mix(tint.B)).ToArgb();
        return true;
    }

    public override void Render(DrawingContext context)
    {
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        image ??= RenderTriangle();
        context.DrawImage(image, new Rect(Bounds.Size));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !Pick(e)) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer.Captured == this && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            e.Handled = Pick(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == this)
        {
            Pick(e);
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private bool Pick(PointerEventArgs e)
    {
        Point p = e.GetPosition(this);
        if (Bounds.Width <= 0 || Bounds.Height <= 0 ||
            !TryColor(p.X / Bounds.Width, p.Y / Bounds.Height, hue, out int argb)) return false;
        ColorPicked?.Invoke(argb);
        return true;
    }

    private WriteableBitmap RenderTriangle()
    {
        var bitmap = new WriteableBitmap(new PixelSize(PixelWidth, PixelHeight), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = bitmap.Lock();
        var row = new int[PixelWidth];
        for (int y = 0; y < PixelHeight; y++)
        {
            for (int x = 0; x < PixelWidth; x++)
                TryColor((x + .5) / PixelWidth, (y + .5) / PixelHeight, hue, out row[x]);
            Marshal.Copy(row, 0, IntPtr.Add(buffer.Address, y * buffer.RowBytes), PixelWidth);
        }
        return bitmap;
    }

    internal void DisposeImage()
    {
        image?.Dispose();
        image = null;
    }
}
