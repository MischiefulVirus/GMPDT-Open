// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace PaintClone;

internal sealed record OnionViewOptions(bool Previous, bool Next, bool FirstFrame,
    int PreviousRgb, int NextRgb, int FirstRgb, int Opacity, bool RemoveWhite)
{
    internal static OnionViewOptions Default => new(true, true, false, 0xFF5279, 0x519BFF, 0x71AE49, 80, true);
}

public sealed partial class MainWindow
{
    internal async Task ConfigureAnimationOnionAsync(Window owner)
    {
        var state = onionViewOptions;
        var previous = new CheckBox { Content = "Show previous frame", IsChecked = state.Previous };
        var next = new CheckBox { Content = "Show next frame", IsChecked = state.Next };
        var first = new CheckBox { Content = "Show first frame behind the current cel", IsChecked = state.FirstFrame };
        var white = new CheckBox { Content = "Remove white paper from ghosts", IsChecked = state.RemoveWhite };
        var opacity = new NumericUpDown { Minimum = 0, Maximum = 100,
            Value = Math.Round(state.Opacity * 100m / 255m), Increment = 1, ClipValueToMinMax = true, FormatString = "0" };
        AutomationProperties.SetName(opacity, "Onion opacity, percent");
        var p = ColorInput("Previous tint", state.PreviousRgb);
        var n = ColorInput("Next tint", state.NextRgb);
        var f = ColorInput("First-frame tint", state.FirstRgb);
        var panel = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 6,
            Children = { previous, new TextBlock { Text = "Previous tint" }, p,
                next, new TextBlock { Text = "Next tint" }, n, first, new TextBlock { Text = "First-frame tint" }, f,
                white, new TextBlock { Text = "Onion opacity (%)" }, opacity },
        };
        var warning = new TextBlock { Text = "", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        panel.Children.Add(warning);
        var ok = new Button { Content = "Apply", IsDefault = true, MinWidth = 72 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 72 };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal,
            Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        var dialog = new Window { Title = "Onion Skin Settings", Width = 350, CanResize = false,
            SizeToContent = SizeToContent.Height, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        ok.Click += (_, _) =>
        {
            if (!ParseTint(p.Text, out int prev) || !ParseTint(n.Text, out int after) || !ParseTint(f.Text, out int background))
            { warning.Text = "Use six hexadecimal digits for each tint (for example #FF5279)."; return; }
            dialog.Close(new OnionViewOptions(previous.IsChecked == true, next.IsChecked == true,
                first.IsChecked == true, prev, after, background,
                (int)Math.Round(Math.Clamp(opacity.Value ?? 0, 0, 100) * 255 / 100), white.IsChecked == true));
        };
        cancel.Click += (_, _) => dialog.Close();
        var updated = await dialog.ShowDialog<OnionViewOptions>(owner);
        if (updated != null && !windowClosed)
        {
            onionViewOptions = updated;
            RefreshOnionNeighbours();
        }

        static TextBox ColorInput(string label, int value)
        {
            var box = new TextBox { Text = $"#{value:X6}", MaxLength = 7 };
            AutomationProperties.SetName(box, label);
            return box;
        }

        static bool ParseTint(string value, out int rgb)
        {
            var hex = value.AsSpan().Trim();
            if (!hex.IsEmpty && hex[0] == '#') hex = hex[1..];
            rgb = 0;
            return hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
        }
    }
}
