// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace PaintClone
{
    internal sealed class BrushProceduralEditor
    {
        internal static readonly string Example = """
            # Variable-width ink with seeded hues
            size = mix(0.35, 1.2, pressure)
            opacity = 1 - 0.6 * speed
            spacing = 1 + 0.5 * sin(distance * pi)
            hue = 25 * (noise(floor(distance)) - 0.5)
            """;

        private readonly TextBox source;
        private readonly TextBlock status;
        internal Control Content { get; }
        internal string Script { get; private set; }
        internal string Error { get; private set; }
        internal event Action Changed;

        internal BrushProceduralEditor(string initialScript)
        {
            source = new TextBox
            {
                Text = initialScript ?? string.Empty,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                MaxLength = BrushProceduralProgram.MaxCharacters,
                Watermark = "size = 0.35 + 0.65 * pressure",
                FontFamily = new FontFamily("monospace"),
                MinHeight = 120, MaxHeight = 208,
            };
            AutomationProperties.SetName(source, "Brush formula source");
            status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(status, "Brush formula status");
            var insert = new Button { Content = "Insert example" };
            insert.Click += (_, _) => { source.Text = Example; source.Focus(); };
            var clear = new Button { Content = "Clear script" };
            clear.Click += (_, _) => source.Text = string.Empty;
            Content = new ScrollViewer
            {
                Content = new StackPanel
                {
                    Spacing = 9,
                    Margin = new Avalonia.Thickness(0, 0, 8, 4),
                    Children =
                    {
                        Help("Enter one formula per line. Blank lines and # comments are ignored."),
                        source, status,
                        new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { insert, clear } },
                        Help("Inputs: pressure and speed (0–1), distance (brush diameters), and pi."),
                        Help("Outputs: size ×0.05–2, opacity ×0–1, spacing ×0.25–4, angle ±360°, and hue ±180°. Ribbons use size and opacity only."),
                        Help("Functions: sin, cos, abs, floor, fract, clamp(x), noise(x), min(a,b), max(a,b), pow(a,b), mix(a,b,t)."),
                    },
                },
            };
            source.TextChanged += (_, _) => Refresh();
            Refresh();
        }

        private void Refresh()
        {
            bool valid = BrushProceduralProgram.TryCompile(source.Text, out var program, out var error);
            Error = error;
            Script = valid && program != null ? source.Text.Trim() : null;
            status.Text = error ?? (Script == null ? "No formulas applied." : "Valid. Try it on the test pad.");
            Changed?.Invoke();
        }

        private static TextBlock Help(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    }
}
