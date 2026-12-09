// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace PaintClone;

internal sealed class BrushLabPassEditor
{
    private readonly Row[] rows;
    internal Control Content { get; }
    internal event Action Changed;

    private sealed record Row(CheckBox Enabled, NumericUpDown Width, NumericUpDown X, NumericUpDown Y,
        NumericUpDown Opacity, CheckBox Secondary, CheckBox Clip, ComboBox Blend);

    internal BrushLabPassEditor(BrushPass[] initial)
    {
        var stack = new StackPanel { Spacing = 8 };
        rows = new Row[2];
        for (int i = 0; i < rows.Length; i++)
        {
            string name = $"Overlay {i + 1}";
            bool active = initial != null && i < initial.Length;
            BrushPass p = active ? initial[i] : new BrushPass();
            var enabled = new CheckBox { Content = name, IsChecked = active };
            var width = Number("Width ×", p.Width, .1m, 2m, .05m);
            var x = Number("Horizontal offset ×", p.OffsetX, -2, 2, .05m);
            var y = Number("Vertical offset ×", p.OffsetY, -2, 2, .05m);
            var opacity = Number("Opacity %", p.Opacity * 100, 0, 100, 1);
            var secondary = new CheckBox { Content = "Use secondary color", IsChecked = p.Secondary };
            var clip = new CheckBox { Content = "Clip to base stroke", IsChecked = p.ClipToBase };
            var blend = new ComboBox { ItemsSource = Enum.GetNames<BrushPassBlend>(), SelectedIndex = (int)p.Blend };
            AutomationProperties.SetName(blend, $"{name} blend mode");
            var fields = new WrapPanel { ItemSpacing = 9, LineSpacing = 6, IsEnabled = active };
            fields.Children.Add(Field("Width ×", width));
            fields.Children.Add(Field("Horizontal offset ×", x));
            fields.Children.Add(Field("Vertical offset ×", y));
            fields.Children.Add(Field("Opacity %", opacity));
            fields.Children.Add(Field("Blend", blend));
            fields.Children.Add(secondary);
            fields.Children.Add(clip);
            stack.Children.Add(enabled);
            stack.Children.Add(fields);
            rows[i] = new Row(enabled, width, x, y, opacity, secondary, clip, blend);

            enabled.IsCheckedChanged += (_, _) => { fields.IsEnabled = enabled.IsChecked == true; Changed?.Invoke(); };
            secondary.IsCheckedChanged += (_, _) => Changed?.Invoke();
            clip.IsCheckedChanged += (_, _) => Changed?.Invoke();
            blend.SelectionChanged += (_, _) => Changed?.Invoke();

            NumericUpDown Number(string label, float value, decimal min, decimal max, decimal step)
            {
                var control = new NumericUpDown
                {
                    Minimum = min, Maximum = max, Value = (decimal)value, Increment = step,
                    FormatString = "0.##", Width = 100, ClipValueToMinMax = true,
                };
                AutomationProperties.SetName(control, $"{name} {label}");
                control.ValueChanged += (_, _) => Changed?.Invoke();
                return control;
            }
        }
        Content = new Expander { Header = "Stacked brush passes", Content = stack };
    }

    internal BrushPass[] Read()
    {
        var enabled = new List<BrushPass>(2);
        foreach (var row in rows)
            if (row.Enabled.IsChecked == true)
                enabled.Add(new BrushPass((float)(row.Width.Value ?? .5m), (float)(row.X.Value ?? 0),
                    (float)(row.Y.Value ?? 0), (float)(row.Opacity.Value ?? 100) / 100,
                    row.Secondary.IsChecked == true, (BrushPassBlend)Math.Clamp(row.Blend.SelectedIndex, 0, 2),
                    row.Clip.IsChecked == true));
        return enabled.Count > 0 ? enabled.ToArray() : null;
    }

    private static Control Field(string label, Control content) => new StackPanel
    {
        VerticalAlignment = VerticalAlignment.Center,
        Spacing = 2, Children = { new TextBlock { Text = label }, content },
    };
}
