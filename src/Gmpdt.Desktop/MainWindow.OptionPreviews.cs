// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using SkiaSharp;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone;

// Display-only option visuals. Strings stay as the controls' data so keyboard selection,
// automation names, and the document's enum/shape ordering do not depend on visual trees.
internal sealed class OptionPreview : Control
{
    private readonly Action<DrawingContext, IBrush> draw;
    internal IReadOnlyList<Color> Colors { get; }
    internal Geometry Shape { get; }
    internal IDashStyle LinePattern { get; }

    static OptionPreview() => AffectsRender<OptionPreview>(TextElement.ForegroundProperty);

    private OptionPreview(double width, Action<DrawingContext, IBrush> draw,
        IReadOnlyList<Color> colors = null, Geometry shape = null, IDashStyle linePattern = null)
    {
        Width = width;
        Height = 17;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        ClipToBounds = true;
        this.draw = draw;
        Colors = colors ?? Array.Empty<Color>();
        Shape = shape;
        LinePattern = linePattern;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (TextElement.GetForeground(this) is { } foreground)
            draw(context, foreground);
    }

    internal static Control Row(string name, OptionPreview preview, bool nameTooltip = true)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 6,
        };
        var label = new TextBlock
        {
            Text = name,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (preview != null) row.Children.Add(preview);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        if (nameTooltip && !string.IsNullOrWhiteSpace(name)) ToolTip.SetTip(row, name);
        return row;
    }

    internal static OptionPreview Line(SD2D.DashStyle style)
    {
        var segments = SD.Pen.GetStandardDashPattern(style);
        var dash = segments.IsEmpty ? null : new DashStyle(segments.ToArray().Select(length => (double)length), 0);
        return new OptionPreview(32, (ctx, ink) =>
            ctx.DrawLine(new Pen(ink, 1.75, dash, dash == null ? PenLineCap.Round : PenLineCap.Flat),
                new Point(1.5, 8.5), new Point(30.5, 8.5)), linePattern: dash);
    }

    internal static OptionPreview Blend(BlendMode mode)
    {
        const int Base = unchecked((int)0xff5375cb);
        const int Top = unchecked((int)0xffd97645);
        const float Opacity = .72f;
        Color left = Color.FromUInt32(unchecked((uint)Base));
        Color overlap = Color.FromUInt32(unchecked((uint)LayerBlending.Composite(Base, Top, Opacity, mode)));
        Color right = Color.FromUInt32(unchecked((uint)Top));
        var samples = new[] { new SolidColorBrush(left), new SolidColorBrush(overlap), new SolidColorBrush(right) };
        return new OptionPreview(23, (ctx, ink) =>
        {
            ctx.FillRectangle(samples[0], new Rect(1.5, 3.5, 13, 10));
            ctx.FillRectangle(samples[2], new Rect(8.5, 6.5, 13, 9));
            ctx.FillRectangle(samples[1], new Rect(8.5, 6.5, 6, 7));
            var pen = new Pen(ink, .7);
            ctx.DrawRectangle(null, pen, new Rect(1.5, 3.5, 13, 10));
            ctx.DrawRectangle(null, pen, new Rect(8.5, 6.5, 13, 9));
        }, new[] { left, overlap, right });
    }

    private static readonly Lazy<IReadOnlyDictionary<string, Geometry>> ShapeGeometries = new(() =>
        OriginalShapeGeometry.Names.Select((name, kind) => (name, geometry: BuildShape(kind)))
            .ToDictionary(item => item.name, item => item.geometry, StringComparer.Ordinal));

    private static Geometry BuildShape(int kind)
    {
        if (kind == 0) return new LineGeometry(new Point(2, 14), new Point(16, 3));
        var source = new SD.RectangleF(0, 0, 108, 84);
        var points = kind == 4
            ? new[] { new SD.PointF(0, 62), new SD.PointF(22, 9), new SD.PointF(56, 29), new SD.PointF(76, 0),
                new SD.PointF(108, 57), new SD.PointF(72, 84), new SD.PointF(33, 69) } : null;
        using var path = OriginalShapeGeometry.BuildPath(kind, source, points, source);
        path.Path.Transform(SKMatrix.CreateScale(14f / source.Width, 12f / source.Height));
        path.Path.Offset(2, 2.5f);
        return Geometry.Parse(path.Path.ToSvgPathData());
    }

    internal static OptionPreview PresetShape(string name) => name != null && ShapeGeometries.Value.TryGetValue(name, out var outline)
        ? new OptionPreview(18, (ctx, ink) => ctx.DrawGeometry(null, new Pen(ink, 1.4)
        { LineJoin = PenLineJoin.Round, LineCap = PenLineCap.Round }, outline), shape: outline) : null;

    private static readonly IBrush CheckerLight = new SolidColorBrush(Color.FromRgb(221, 221, 221));
    private static readonly IBrush CheckerDark = new SolidColorBrush(Color.FromRgb(139, 139, 139));

    internal static OptionPreview Palette(IReadOnlyList<Color> colors)
    {
        int count = Math.Min(5, colors.Count);
        if (count == 0) return null;
        // Show representative points across the full palette, not only its first row of grays.
        var shown = Enumerable.Range(0, count).Select(i => colors[count == 1 ? 0 : i * (colors.Count - 1) / (count - 1)]).ToArray();
        var fills = shown.Select(color => new SolidColorBrush(color)).ToArray();
        return new OptionPreview(39, (ctx, ink) =>
        {
            for (int i = 0; i < count; i++)
            {
                double x = 2 + i * 7;
                var tile = new Rect(x, 4, 7, 9);
                if (shown[i].A < 255)
                {
                    ctx.FillRectangle(CheckerLight, tile);
                    ctx.FillRectangle(CheckerDark, new Rect(x, 4, 3.5, 4.5));
                    ctx.FillRectangle(CheckerDark, new Rect(x + 3.5, 8.5, 3.5, 4.5));
                }
                ctx.FillRectangle(fills[i], tile);
            }
            ctx.DrawRectangle(null, new Pen(ink, .75), new Rect(2, 4, count * 7, 9));
        }, shown);
    }

    internal static void ApplyBlend(ComboBox box) => Apply(box, Enum.GetNames<BlendMode>(),
        name => Enum.TryParse<BlendMode>(name, out var blend) ? Blend(blend) : null, 155);

    internal static void Apply(ComboBox box, IEnumerable<string> names, Func<string, OptionPreview> preview, double minPopup)
    {
        var visuals = new FuncDataTemplate<string>((name, _) => Row(name, preview(name)));
        box.ItemTemplate = visuals;
        box.SelectionBoxItemTemplate = visuals;
        box.ItemsSource = names;
        box.TemplateApplied += (_, args) =>
        {
            if (args.NameScope.Find<Popup>("PART_Popup")?.Child is Control surface)
                surface.MinWidth = minPopup;
        };
    }
}

public sealed partial class MainWindow
{
    private static readonly string[] LineStyleLabels = { "Solid line", "Dashed", "Dotted", "Dash dot", "Dash dot dot" };

    private void InitializeOptionPreviews()
    {
        OptionPreview.ApplyBlend(this.FindControl<ComboBox>("BlendBox"));
        var lines = this.FindControl<ComboBox>("LineStyle");
        OptionPreview.Apply(lines, LineStyleLabels, name =>
        {
            int index = Array.IndexOf(LineStyleLabels, name);
            return index >= 0 ? OptionPreview.Line((SD2D.DashStyle)index) : null;
        }, 150);
        lines.SelectedIndex = 0;
        var shapes = this.FindControl<ComboBox>("ShapePreset");
        OptionPreview.Apply(shapes, OriginalShapeGeometry.Names, OptionPreview.PresetShape, 190);
        shapes.SelectedIndex = 0;
    }
}
