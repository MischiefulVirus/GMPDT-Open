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

    internal static string BlendGlyphPath(BlendMode mode) => mode switch
    {
        BlendMode.Normal => "M 4,4 H 14 V 13 H 4 Z",
        BlendMode.Multiply => "M 4,4 L 14,13 M 14,4 L 4,13",
        BlendMode.Additive => "M 9,3 V 14 M 3,8.5 H 15",
        BlendMode.ColorBurn => "M 3,14 Q 1,9 6,6 Q 6,10 9,9 Q 13,6 10,2 Q 17,6 15,12 Q 14,15 11,15 M 7,15 Q 5,12 9,11",
        BlendMode.ColorDodge => "M 10,2 L 4,9 H 8 L 7,15 L 15,7 H 11 Z",
        BlendMode.Overlay => "M 3,3 H 12 V 11 H 3 Z M 7,11 V 14 H 16 V 6 H 12",
        BlendMode.Difference => "M 4,13 L 14,4 M 4,5 H 6 M 12,12 H 14",
        BlendMode.Negation => "M 3,8.5 C 3,1 15,1 15,8.5 C 15,16 3,16 3,8.5 Z M 5,12 L 13,5",
        BlendMode.Lighten => "M 9,14 V 3 M 4,8 L 9,3 L 14,8",
        BlendMode.Darken => "M 9,3 V 14 M 4,9 L 9,14 L 14,9",
        BlendMode.Screen => "M 6,7 A 3,3 0 1 0 12,7 A 3,3 0 1 0 6,7 M 9,1 V 2 M 3,3 L 4,4 M 15,3 L 14,4 M 2,7 H 3 M 15,7 H 16 M 4,10 L 3,11 M 14,10 L 15,11 M 9,12 V 13",
        BlendMode.Xor => "M 2,8.5 L 6,4 L 9,8.5 L 6,13 Z M 9,8.5 L 12,4 L 16,8.5 L 12,13 Z",
        BlendMode.Reflect => "M 3,5 H 8 L 5,8 L 8,11 H 3 Z M 15,5 H 10 L 13,8 L 10,11 H 15 Z",
        BlendMode.Glow => "M 9,2 Q 10,7 16,8.5 Q 10,10 9,15 Q 8,10 2,8.5 Q 8,7 9,2 Z",
        BlendMode.LinearBurn => "M 2,4 L 7,9 L 10,7 L 15,13 M 11,13 H 15 V 9",
        BlendMode.DarkerColor => "M 6,3 A 5,5 0 1 0 12,11 A 6,6 0 0 1 6,3 Z",
        BlendMode.LighterColor => "M 9,2 L 16,9 L 9,15 L 2,9 Z M 6,9 H 12",
        BlendMode.SoftLight => "M 2,10 C 5,10 5,5 9,5 C 13,5 13,10 16,10",
        BlendMode.VividLight => "M 4,5 L 7,10 L 9,6 L 12,11 L 15,4 M 3,13 L 5,12",
        BlendMode.LinearLight => "M 3,12 L 14,3 M 10,3 H 14 V 7 M 3,8 V 12 H 7",
        BlendMode.PinLight => "M 6,3 H 12 L 11,7 L 14,10 H 4 L 7,7 Z M 9,10 V 15",
        BlendMode.HardMix => "M 3,3 H 15 V 14 H 3 Z M 3,8.5 H 15 M 9,3 V 14 M 4,7 L 7,4 M 11,13 L 14,10",
        BlendMode.Divide => "M 3,8.5 H 15 M 8.5,3.5 H 9.5 M 8.5,13.5 H 9.5",
        BlendMode.Hue => "M 5,5 A 5,5 0 1 1 4,11 M 3,2 V 6 H 7",
        BlendMode.Saturation => "M 9,2 C 8,4 4,8 4,11 A 5,4 0 0 0 14,11 C 14,8 10,4 9,2 Z M 7,11 Q 7,13 9,13",
        BlendMode.Color => "M 8,3 A 6,6 0 1 0 8,15 C 10,15 10,13 9,12 C 8,10 11,10 13,10 C 17,10 14,3 8,3 Z M 5,7 H 5.25 M 8,5.5 H 8.25 M 11,6.5 H 11.25",
        BlendMode.Luminosity => "M 9,2 A 6,6.5 0 1 0 9,15 A 6,6.5 0 1 0 9,2 M 9,2 V 15 M 10,5 L 13,8 M 10,9 L 13,12",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static readonly Lazy<IReadOnlyDictionary<BlendMode, Geometry>> BlendGlyphs = new(() =>
        Enum.GetValues<BlendMode>().ToDictionary(mode => mode, mode => Geometry.Parse(BlendGlyphPath(mode))));

    internal static OptionPreview Blend(BlendMode mode)
    {
        const int Base = unchecked((int)0xff5375cb);
        const int Top = unchecked((int)0xffd97645);
        const float Opacity = .72f;
        Color left = Color.FromUInt32(unchecked((uint)Base));
        Color overlap = Color.FromUInt32(unchecked((uint)LayerBlending.Composite(Base, Top, Opacity, mode)));
        Color right = Color.FromUInt32(unchecked((uint)Top));
        var chip = new SolidColorBrush(overlap);
        var glyph = BlendGlyphs.Value[mode];
        return new OptionPreview(23, (ctx, ink) =>
        {
            ctx.DrawGeometry(null, new Pen(ink, 1.35)
            {
                LineJoin = PenLineJoin.Round,
                LineCap = PenLineCap.Round,
            }, glyph);
            // The symbol distinguishes the mode without relying on color; this tiny
            // swatch keeps the real compositing sample visible beside it.
            ctx.DrawRectangle(chip, new Pen(ink, .65), new Rect(19, 5, 3, 7));
        }, new[] { left, overlap, right }, shape: glyph);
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
