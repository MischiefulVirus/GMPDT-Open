// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;

namespace PaintClone
{
    internal readonly record struct PenPressureSettings(bool Size, bool Opacity, double Curve)
    {
        internal static PenPressureSettings Default => new(true, false, 1);
        internal const decimal MinimumCurve = .25m;
        internal const decimal MaximumCurve = 4m;
        internal bool Enabled => Size || Opacity;

        internal float Map(float pressure)
        {
            float normalized = float.IsFinite(pressure) ? Math.Clamp(pressure, 0f, 1f) : 1f;
            double exponent = double.IsFinite(Curve)
                ? Math.Clamp(Curve, (double)MinimumCurve, (double)MaximumCurve) : 1;
            return MathF.Pow(normalized, (float)exponent);
        }

        internal static PenPressureSettings Load(string path)
        {
            try
            {
                if (path == null || !File.Exists(path)) return Default;
                using var stream = File.OpenRead(path);
                var bytes = new byte[1025];
                int count = stream.ReadAtLeast(bytes, bytes.Length, false);
                if (count == bytes.Length) return Default;
                using var doc = JsonDocument.Parse(bytes.AsMemory(0, count));
                var node = doc.RootElement;
                if (!node.TryGetProperty("Version", out var version) || version.GetInt32() != 1 ||
                    !node.TryGetProperty(nameof(Size), out var size) ||
                    !node.TryGetProperty(nameof(Opacity), out var opacity) ||
                    !node.TryGetProperty(nameof(Curve), out var curve) ||
                    !curve.TryGetDouble(out double exponent) || exponent < (double)MinimumCurve || exponent > (double)MaximumCurve)
                    return Default;
                return new PenPressureSettings(size.GetBoolean(), opacity.GetBoolean(), exponent);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
                InvalidOperationException or FormatException or ArgumentException or NotSupportedException)
            {
                return Default;
            }
        }

        internal void Save(string path)
        {
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, "pen-pressure-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew))
                    JsonSerializer.Serialize(stream, new { Version = 1, Size, Opacity, Curve });
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public sealed partial class MainWindow
    {
        private PenPressureSettings penPressureSettings;
        internal PenPressureSettings CurrentPenPressureSettings => penPressureSettings;
        private IPointer penStrokePointer;
        private float penRawPressure = 1;
        private bool penPressureDialogOpen;
        private string penPressurePath;

        private void PaintPenSamples(PointerEventArgs e)
        {
            if (brushRaster == null || doc == null || doc.Active != strokeLayer) return;
            // Avalonia appends the current point to the intermediate points; render
            // every pressure sample in sequence, then invalidate the preview once.
            foreach (var sample in e.GetIntermediatePoints(view))
            {
                penRawPressure = sample.Properties.Pressure;
                UpdateBrushPath(view.ToImageUnclamped(sample.Position));
            }
            doc.Touch();
            view.Refresh();
        }

        private void InitializePenPressure()
        {
            string directory = StudioProfileStore.ResolveDirectory();
            penPressurePath = directory != null ? Path.Combine(directory, "pen-pressure.json") : null;
            penPressureSettings = PenPressureSettings.Load(penPressurePath);
            var editMenu = this.GetLogicalDescendants().OfType<MenuItem>()
                .FirstOrDefault(item => Equals(item.Header, "_Edit"));
            if (editMenu == null) return;
            var command = new MenuItem { Header = "Pen _Pressure…" };
            AutomationProperties.SetName(command, "Pen Pressure");
            command.Click += async (_, _) => await ConfigurePenPressure();
            editMenu.Items.Add(command);
        }

        private async Task ConfigurePenPressure()
        {
            if (penPressureDialogOpen || windowClosed) return;
            var size = new CheckBox { Content = "Pressure changes brush size", IsChecked = penPressureSettings.Size };
            var opacity = new CheckBox { Content = "Pressure changes brush opacity", IsChecked = penPressureSettings.Opacity };
            var curve = new NumericUpDown
            {
                Value = (decimal)penPressureSettings.Curve, Minimum = PenPressureSettings.MinimumCurve,
                Maximum = PenPressureSettings.MaximumCurve, Increment = .25m, FormatString = "0.00",
                ClipValueToMinMax = true, Width = 110, HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(curve, "Pressure curve");
            var prompt = new TextBlock
            {
                Text = "Paintbrush only. A curve of 1 is linear; below 1 is softer and above 1 needs more pressure. Mouse and touch are unaffected.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 76 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 76 };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8, Children = { ok, cancel },
            };
            var dialog = new Window
            {
                Title = "Pen Pressure", Width = 360, SizeToContent = SizeToContent.Height, CanResize = false,
                ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(16), Spacing = 8,
                    Children = { size, opacity, new TextBlock { Text = "Pressure curve" }, curve, prompt, buttons },
                },
            };
            ok.Click += (_, _) =>
            {
                if (curve.Value is decimal exponent)
                    dialog.Close(new PenPressureSettings(size.IsChecked == true, opacity.IsChecked == true, (double)exponent));
            };
            cancel.Click += (_, _) => dialog.Close();
            penPressureDialogOpen = true;
            try
            {
                var result = await dialog.ShowDialog<PenPressureSettings?>(this);
                if (windowClosed || result is not { } updated) return;
                penPressureSettings = updated;
                if (penPressurePath != null)
                {
                    try { updated.Save(penPressurePath); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                    {
                        this.FindControl<TextBlock>("StatusLeft").Text = "Pen pressure saved for this session only.";
                    }
                }
            }
            finally { penPressureDialogOpen = false; }
        }
    }
}
