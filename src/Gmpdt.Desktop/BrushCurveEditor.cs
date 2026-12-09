// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

internal sealed class BrushCurveEditor
{
    private readonly CurvePanel pressureSize, pressureOpacity, pressureSpacing, speedSize, speedOpacity, speedSpacing;
    internal event Action Changed;
    internal Control Content { get; }

    internal BrushCurveEditor(BrushInputCurves curves)
    {
        pressureSize = new("Pressure → size", curves?.PressureSize, 100, true);
        pressureOpacity = new("Pressure → opacity", curves?.PressureOpacity, 100, true);
        pressureSpacing = new("Pressure → spacing", curves?.PressureSpacing, 200, false);
        speedSize = new("Speed → size", curves?.SpeedSize, 200, false);
        speedOpacity = new("Speed → opacity", curves?.SpeedOpacity, 200, false);
        speedSpacing = new("Speed → spacing", curves?.SpeedSpacing, 200, false);
        var stack = new StackPanel
        {
            Spacing = 9, Margin = new Thickness(0, 0, 8, 0),
            Children = { new TextBlock { Text = "Optional curves override the matching Dynamics control. Move from light to heavy pressure, or slow to fast strokes, left to right. Output is a percentage; 100% is unchanged.", TextWrapping = TextWrapping.Wrap } },
        };
        foreach (var panel in new[] { pressureSize, pressureOpacity, pressureSpacing, speedSize, speedOpacity, speedSpacing })
        {
            stack.Children.Add(panel);
            panel.Changed += () => Changed?.Invoke();
        }
        Content = new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    internal BrushInputCurves Read() => new BrushInputCurves(pressureSize.Read(), pressureOpacity.Read(), pressureSpacing.Read(),
        speedSize.Read(), speedOpacity.Read(), speedSpacing.Read()).Normalize();

    private sealed class CurvePanel : StackPanel
    {
        private readonly CheckBox enable;
        private readonly NumericUpDown[] knobs = new NumericUpDown[5];
        private readonly CurveGraph graph;
        internal event Action Changed;

        internal CurvePanel(string name, BrushResponseCurve curve, int maximum, bool ascending)
        {
            Spacing = 3;
            enable = new CheckBox { Content = name, IsChecked = curve != null };
            AutomationProperties.SetName(enable, name);
            graph = new CurveGraph(() => Values(), maximum) { Height = 42, IsVisible = curve != null };
            var values = new WrapPanel { ItemSpacing = 5, LineSpacing = 4, IsVisible = curve != null };
            for (int i = 0; i < knobs.Length; i++)
            {
                var field = new NumericUpDown
                {
                    Width = 74, Minimum = 0, Maximum = maximum, ClipValueToMinMax = true,
                    Value = curve != null ? (decimal)Math.Round(curve.At(i) * 100) : (ascending ? i * 25 : 100),
                    Increment = 1, FormatString = "0", ShowButtonSpinner = false,
                };
                AutomationProperties.SetName(field, $"{name} at {i * 25}%");
                knobs[i] = field;
                values.Children.Add(new StackPanel { Spacing = 1,
                    Children = { new TextBlock { Text = $"{i * 25}% input" }, field } });
                field.ValueChanged += (_, _) => { graph.InvalidateVisual(); Changed?.Invoke(); };
            }
            Children.Add(enable);
            Children.Add(graph);
            Children.Add(values);
            enable.IsCheckedChanged += (_, _) =>
            {
                graph.IsVisible = values.IsVisible = enable.IsChecked == true;
                Changed?.Invoke();
            };
        }

        private BrushResponseCurve Values() => new(
            (float)(knobs[0].Value ?? 0) / 100, (float)(knobs[1].Value ?? 0) / 100,
            (float)(knobs[2].Value ?? 0) / 100, (float)(knobs[3].Value ?? 0) / 100, (float)(knobs[4].Value ?? 0) / 100);

        internal BrushResponseCurve Read() => enable.IsChecked == true ? Values() : null;
    }

    private sealed class CurveGraph(Func<BrushResponseCurve> current, int maximum) : Control
    {
        private static readonly Pen GridPen = new(Brushes.DimGray, 1);
        private static readonly Pen CurvePen = new(Brushes.Turquoise, 2);
        public override void Render(DrawingContext context)
        {
            double w = Bounds.Width - 6, h = Bounds.Height - 6;
            if (w <= 1 || h <= 1) return;
            var curve = current();
            Point PointAt(int i) => new(3 + w * i / 4, 3 + h * (1 - curve.At(i) * 100 / maximum));
            context.FillRectangle(Brushes.Black, new Rect(0, 0, Bounds.Width, Bounds.Height));
            for (int i = 0; i < 5; i++)
            {
                double x = 3 + w * i / 4;
                context.DrawLine(GridPen, new Point(x, 3), new Point(x, 3 + h));
                if (i != 0) context.DrawLine(CurvePen, PointAt(i - 1), PointAt(i));
                context.DrawEllipse(Brushes.Turquoise, null, PointAt(i), 2, 2);
            }
        }
    }
}
