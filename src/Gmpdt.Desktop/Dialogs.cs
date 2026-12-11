// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone
{
    internal enum SaveDecision { Cancel, Save, Discard }

    internal static class Dialogs
    {
        private static Window Shell(string title, double width, double height)
        {
            return new Window
            {
                Title = title,
                Width = width,
                Height = height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
        }

        private static StackPanel Buttons(Button accept, Button cancel)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Thickness(0, 8, 0, 0),
            };
            if (cancel != null) row.Children.Add(cancel);
            row.Children.Add(accept);
            return row;
        }

        private static Button Button(string text, bool primary = false)
        {
            var button = new Button { Content = text, MinWidth = 84, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (primary) button.IsDefault = true;
            return button;
        }

        public static async Task Info(Window owner, string title, string message)
        {
            var window = Shell(title, 420, 200);
            var ok = Button("OK", true);
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
            panel.Children.Add(text);
            panel.Children.Add(Buttons(ok, null));
            window.Content = panel;
            ok.Click += (_, _) => window.Close();
            await window.ShowDialog(owner);
        }

        public static async Task<bool> Confirm(Window owner, string title, string message, bool resizable = false,
            string warning = null)
        {
            var window = Shell(title, resizable ? 520 : 420, resizable ? 340 : 200);
            if (resizable)
            {
                window.CanResize = true;
                window.MinWidth = 320;
                window.MinHeight = 220;
            }
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            var messageView = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            };
            // Give the text the remaining space, not an unbounded StackPanel that
            // can push the consent buttons below the window.
            var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto"), Margin = new Thickness(18) };
            panel.Children.Add(messageView);
            if (!string.IsNullOrEmpty(warning))
            {
                var note = new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
                Grid.SetRow(note, 1);
                panel.Children.Add(note);
            }
            var buttons = Buttons(ok, cancel);
            Grid.SetRow(buttons, 2);
            panel.Children.Add(buttons);
            window.Content = panel;
            bool result = false;
            ok.Click += (_, _) => { result = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<SaveDecision> ConfirmSave(Window owner, string name)
        {
            var window = Shell("Unsaved changes", 450, 152);
            var save = Button("Save", true);
            var discard = Button("Discard");
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            var buttons = Buttons(cancel, null);
            buttons.Children.Insert(0, discard);
            buttons.Children.Insert(0, save);
            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = $"Save changes to {name}?", TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(buttons);
            window.Content = panel;
            SaveDecision result = SaveDecision.Cancel;
            save.Click += (_, _) => { result = SaveDecision.Save; window.Close(); };
            discard.Click += (_, _) => { result = SaveDecision.Discard; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<string> Prompt(Window owner, string title, string label, string initial)
        {
            var window = Shell(title, 420, 210);
            var box = new TextBox { Text = initial ?? string.Empty };
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            var panel = new StackPanel { Spacing = 10, Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock { Text = label });
            panel.Children.Add(box);
            panel.Children.Add(Buttons(ok, cancel));
            window.Content = panel;
            string result = null;
            ok.Click += (_, _) => { result = box.Text; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            window.Opened += (_, _) => box.Focus();
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<(int Width, int Height)?> SizePicker(Window owner, string title,
            int width, int height, int max = 20000)
        {
            var size = await ImageSizePicker(owner, title, width, height, max, chooseBackground: false);
            return size is { } selected ? (selected.Width, selected.Height) : null;
        }

        public static Task<(int Width, int Height, bool White)?> NewImage(Window owner) =>
            ImageSizePicker(owner, "New Image", 800, 600, 20000, chooseBackground: true);

        private static async Task<(int Width, int Height, bool White)?> ImageSizePicker(Window owner, string title,
            int width, int height, int max, bool chooseBackground)
        {
            var window = Shell(title, 380, chooseBackground ? 265 : 230);
            var w = new NumericUpDown { Minimum = 1, Maximum = max, Value = Math.Clamp(width, 1, max), Increment = 1 };
            var h = new NumericUpDown { Minimum = 1, Maximum = max, Value = Math.Clamp(height, 1, max), Increment = 1 };
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto,Auto"),
                ColumnSpacing = 10,
                RowSpacing = 10,
            };
            grid.Children.Add(new TextBlock { Text = "Width", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(w, 1);
            grid.Children.Add(w);
            var hLabel = new TextBlock { Text = "Height", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(hLabel, 1);
            grid.Children.Add(hLabel);
            Grid.SetColumn(h, 1);
            Grid.SetRow(h, 1);
            grid.Children.Add(h);
            ComboBox background = null;
            if (chooseBackground)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                background = new ComboBox { ItemsSource = new[] { "White", "Transparent" }, SelectedIndex = 0 };
                var label = new TextBlock { Text = "Background", VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(label, 2);
                Grid.SetRow(background, 2);
                Grid.SetColumn(background, 1);
                grid.Children.Add(label);
                grid.Children.Add(background);
            }
            var panel = new StackPanel { Spacing = 12, Margin = new Thickness(18) };
            panel.Children.Add(grid);
            panel.Children.Add(Buttons(ok, cancel));
            window.Content = panel;
            (int, int, bool)? result = null;
            ok.Click += (_, _) =>
            {
                result = ((int)(w.Value ?? 1), (int)(h.Value ?? 1), background?.SelectedIndex != 1);
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(owner);
            return result;
        }

        public static async Task<System.Drawing.Color?> ColorPicker(Window owner, System.Drawing.Color initial,
            string title = "Choose Color", bool allowAlpha = true)
        {
            var window = Shell(title, 380, 330);
            var preview = new Border
            {
                Height = 44,
                CornerRadius = new CornerRadius(4),
                BorderBrush = new SolidColorBrush(Color.Parse("#555555")),
                BorderThickness = new Thickness(1),
            };
            if (!allowAlpha) initial = System.Drawing.Color.FromArgb(initial.R, initial.G, initial.B);
            string FormatHex(Color color) => allowAlpha ? $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}" :
                EditorThemePalette.Hex(color);
            var hex = new TextBox { Text = FormatHex(Color.FromArgb(initial.A, initial.R, initial.G, initial.B)) };
            var sliders = new Slider[4];
            var labels = new string[] { "Red", "Green", "Blue", "Alpha" };
            byte[] values = { initial.R, initial.G, initial.B, initial.A };
            var stack = new StackPanel { Spacing = 8, Margin = new Thickness(18) };
            void Apply(int index, byte value)
            {
                values[index] = value;
                var color = Color.FromArgb(values[3], values[0], values[1], values[2]);
                preview.Background = new SolidColorBrush(color);
                hex.Text = FormatHex(color);
            }
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                var slider = new Slider { Minimum = 0, Maximum = 255, Value = values[i] };
                slider.ValueChanged += (_, e) => Apply(index, (byte)Math.Round(e.NewValue));
                sliders[i] = slider;
                if (!allowAlpha && i == 3) continue;
                stack.Children.Add(new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = labels[i], FontSize = 12 },
                        slider,
                    },
                });
            }
            void ApplyHex()
            {
                if (TryParseHex(hex.Text, out var color))
                    SetSliders(sliders, allowAlpha ? color : System.Drawing.Color.FromArgb(color.R, color.G, color.B));
            }
            hex.LostFocus += (_, _) => ApplyHex();
            preview.Background = new SolidColorBrush(Color.FromArgb(initial.A, initial.R, initial.G, initial.B));
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            stack.Children.Add(preview);
            stack.Children.Add(hex);
            stack.Children.Add(Buttons(ok, cancel));
            window.Content = new ScrollViewer { Content = stack };
            System.Drawing.Color? result = null;
            ok.Click += (_, _) =>
            {
                if (!allowAlpha) ApplyHex();
                result = System.Drawing.Color.FromArgb(values[3], values[0], values[1], values[2]);
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(owner);
            return result;
        }

        private static void SetSliders(Slider[] sliders, System.Drawing.Color color)
        {
            sliders[0].Value = color.R;
            sliders[1].Value = color.G;
            sliders[2].Value = color.B;
            sliders[3].Value = color.A;
        }

        public static bool TryParseHex(string text, out System.Drawing.Color color)
        {
            color = System.Drawing.Color.Black;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var value = text.Trim().TrimStart('#');
            if (value.Length == 6) value = "FF" + value;
            if (value.Length != 8 ||
                !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb)) return false;
            color = System.Drawing.Color.FromArgb((int)((argb >> 24) & 255), (int)((argb >> 16) & 255),
                (int)((argb >> 8) & 255), (int)(argb & 255));
            return true;
        }

        /// <summary>
        /// Builds the parameter dialog without showing it, so the caller can drive the live
        /// preview against the canvas. The caller owns the dialog lifecycle and result.
        /// <paramref name="defaults"/> supplies palette-resolved initial values (for example
        /// ColorSlot primary/secondary ARGB) without mutating the canonical Effect.
        /// </summary>
        public static EffectParameterDialog CreateEffectParameters(Effect effect, double[] defaults = null)
        {
            var window = Shell(effect.Name, 470, Math.Min(620, 240 + effect.Ps.Length * 58));
            var stack = new StackPanel { Spacing = 10, Margin = new Thickness(18) };
            var readers = new List<Func<double>>();
            Action notifyChanged = null;

            if (effect.Description != null)
                stack.Children.Add(new TextBlock
                {
                    Text = effect.Description, FontSize = 12, Width = 285, TextWrapping = TextWrapping.Wrap,
                });

            for (int i = 0; i < effect.Ps.Length; i++)
            {
                var parameter = effect.Ps[i];
                double initial = defaults != null && i < defaults.Length ? defaults[i] : parameter.Def;
                if (parameter.Choices != null)
                {
                    var combo = new ComboBox { ItemsSource = parameter.Choices, SelectedIndex = Math.Clamp((int)initial, 0, parameter.Choices.Length - 1) };
                    stack.Children.Add(new TextBlock { Text = parameter.Name, FontSize = 12 });
                    stack.Children.Add(combo);
                    combo.SelectionChanged += (_, _) => notifyChanged?.Invoke();
                    readers.Add(() => Math.Clamp(combo.SelectedIndex, 0, parameter.Choices.Length - 1));
                    continue;
                }
                if (parameter.Color)
                {
                    var color = System.Drawing.Color.FromArgb(unchecked((int)(long)initial));
                    var hex = new TextBox { Text = $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}" };
                    var pick = Button("Pick…");
                    pick.Click += async (_, _) =>
                    {
                        TryParseHex(hex.Text, out var current);
                        var chosen = await ColorPicker(window, current, parameter.Name);
                        if (chosen is { } c) hex.Text = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
                    };
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
                    row.Children.Add(hex);
                    Grid.SetColumn(pick, 1);
                    row.Children.Add(pick);
                    stack.Children.Add(new TextBlock { Text = parameter.Name, FontSize = 12 });
                    stack.Children.Add(row);
                    hex.TextChanged += (_, _) => notifyChanged?.Invoke();
                    readers.Add(() =>
                    {
                        if (!TryParseHex(hex.Text, out var c)) return initial;
                        return unchecked((int)((uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | (uint)c.B));
                    });
                    continue;
                }

                var label = new TextBlock { Text = parameter.Name, FontSize = 12 };
                var valueLabel = new TextBlock { Text = Format(parameter, initial), HorizontalAlignment = HorizontalAlignment.Right };
                var slider = new Slider
                {
                    Minimum = parameter.Min,
                    Maximum = parameter.Max,
                    Value = Math.Clamp(initial, parameter.Min, parameter.Max),
                };
                slider.ValueChanged += (_, e) =>
                {
                    valueLabel.Text = Format(parameter, e.NewValue);
                    notifyChanged?.Invoke();
                };
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                header.Children.Add(label);
                Grid.SetColumn(valueLabel, 1);
                header.Children.Add(valueLabel);
                stack.Children.Add(header);
                stack.Children.Add(slider);
                readers.Add(() => parameter.Int ? Math.Round(slider.Value) : slider.Value);
            }

            var status = new TextBlock { Text = "Rendering preview…", FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var apply = Button("Apply", true);
            apply.IsEnabled = false;
            var cancel = Button("Cancel");
            cancel.IsCancel = true;
            stack.Children.Add(status);
            stack.Children.Add(Buttons(apply, cancel));
            window.Content = new ScrollViewer { Content = stack };

            var dialog = new EffectParameterDialog(window, apply, status,
                () => readers.ConvertAll(reader => reader()).ToArray());
            notifyChanged = dialog.NotifyChanged;
            apply.Click += (_, _) => dialog.Accept();
            cancel.Click += (_, _) => window.Close();
            return dialog;
        }

        private static string Format(Param parameter, double value) =>
            parameter.Int ? ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture)
                          : value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>Parameter controls for an effect, driven by the caller through a live preview.</summary>
    internal sealed class EffectParameterDialog
    {
        private readonly Func<double[]> readValues;

        internal EffectParameterDialog(Window window, Button apply, TextBlock status, Func<double[]> readValues)
        {
            Window = window;
            Apply = apply;
            Status = status;
            this.readValues = readValues;
        }

        public Window Window { get; }
        public Button Apply { get; }
        public TextBlock Status { get; }
        public bool Accepted { get; private set; }

        public event Action Changed;

        public double[] ReadValues() => readValues();

        internal void NotifyChanged() => Changed?.Invoke();

        internal void Accept()
        {
            Accepted = true;
            Window.Close();
        }
    }
}
