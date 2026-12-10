// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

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
        }

        private Control BuildPenSettingsPage(Window owner)
        {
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
                Text = "Applies to the Paintbrush, not mouse or touch input. A curve of 1 is linear. Lower values produce thicker or more opaque marks with light pressure.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
            var apply = new Button
            {
                Content = "Apply pen settings", MinWidth = 110, HorizontalAlignment = HorizontalAlignment.Left,
            };
            var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            AutomationProperties.SetName(status, "Pen settings status");
            apply.Click += (_, _) =>
            {
                if (windowClosed || curve.Value is not decimal exponent) return;
                var updated = new PenPressureSettings(size.IsChecked == true, opacity.IsChecked == true,
                    (double)Math.Clamp(exponent, PenPressureSettings.MinimumCurve, PenPressureSettings.MaximumCurve));
                penPressureSettings = updated;
                try
                {
                    if (penPressurePath != null) updated.Save(penPressurePath);
                    status.Text = penPressurePath == null
                        ? "Applied for this session. A settings folder was not available."
                        : "Pen settings saved.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    status.Text = "Applied for this session, but the settings could not be saved.";
                }
            };
            return new StackPanel
            {
                Spacing = 8,
                Children = { prompt, size, opacity, new TextBlock { Text = "Pressure curve" }, curve, apply, status },
            };
        }
    }
}
