// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SkiaSharp;

namespace PaintClone
{
    /// <summary>
    /// A per-user folder of custom brush presets. Reads are bounded and skip corrupt files,
    /// and writes are deduplicated by brush name and replaced atomically so an interrupted
    /// save cannot leave a partial preset behind. The default folder lives under the app's
    /// local config directory; nothing outside this folder is ever written.
    /// </summary>
    public sealed class CustomBrushLibrary
    {
        public const int MaxPresetBytes = 2 * 1024 * 1024;
        public const int MaxNameLength = 80;
        public const int MaxTipSide = 256;

        public CustomBrushLibrary(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException("A brush library folder is required.", nameof(folder));
            Folder = Path.GetFullPath(folder);
        }

        public string Folder { get; }

        public static CustomBrushLibrary CreateDefault()
        {
            string directory = StudioProfileStore.ResolveDirectory();
            if (string.IsNullOrWhiteSpace(directory))
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(local)) return null;
                directory = Path.Combine(local, "PaintClone");
            }
            return new CustomBrushLibrary(Path.Combine(directory, "Brushes"));
        }

        /// <summary>Loads every readable preset in the library, ordered by name.</summary>
        public IReadOnlyList<BrushPreset> Load()
        {
            var presets = new List<BrushPreset>();
            if (!Directory.Exists(Folder)) return presets;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in Directory.EnumerateFiles(Folder, "*.json")
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var loaded = BrushPreset.Load(path);
                    if (!TryValidate(loaded, out var preset, out _)) continue;
                    if (seen.Add(preset.Name)) presets.Add(preset);
                }
                catch (Exception error) when (IsBrushFileError(error))
                {
                    System.Diagnostics.Trace.WriteLine(error);
                }
            }
            return presets.OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        /// <summary>
        /// Validates and writes a preset into the library. A preset with an existing name
        /// replaces the earlier file instead of stacking duplicates.
        /// </summary>
        public BrushPreset Save(BrushPreset preset)
        {
            if (!TryValidate(preset, out var normalized, out string error))
                throw new InvalidDataException(error);

            Directory.CreateDirectory(Folder);
            string target = Path.Combine(Folder, SafeFileToken(normalized.Name) + ".json");
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                normalized.Save(temp);
                File.Move(temp, target, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            return normalized;
        }

        /// <summary>True when two presets have the same metadata and identical tip pixels.</summary>
        public static bool BrushesEquivalent(BrushPreset a, BrushPreset b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a is null || b is null) return false;
            if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal) ||
                a.Seed != b.Seed || a.Grain != b.Grain || a.Scatter != b.Scatter ||
                a.Rotation != b.Rotation || a.RotationJitter != b.RotationJitter ||
                a.FollowStroke != b.FollowStroke || a.TextureScale != b.TextureScale ||
                a.WetMix != b.WetMix || a.Taper != b.Taper || a.DualColor != b.DualColor ||
                a.Stabilization != b.Stabilization || a.TipWidth != b.TipWidth ||
                a.TipHeight != b.TipHeight || a.DefaultHardness != b.DefaultHardness ||
                a.DefaultSize != b.DefaultSize || a.DefaultSpacing != b.DefaultSpacing ||
                a.Opacity != b.Opacity) return false;
            if (a.Tip is null || b.Tip is null) return a.Tip is null && b.Tip is null;
            return a.Tip.SequenceEqual(b.Tip);
        }

        /// <summary>
        /// Clamps the numeric dynamics to the same ranges the WinForms loader applied and
        /// rejects unusable names or tip dimensions. Returns the normalized preset.
        /// </summary>
        internal static bool TryValidate(BrushPreset input, out BrushPreset normalized, out string error)
        {
            normalized = null;
            error = null;
            if (input == null)
            {
                error = "The brush preset is empty.";
                return false;
            }

            string name = (input.Name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                error = "The brush needs a name.";
                return false;
            }
            if (name.Length > MaxNameLength)
            {
                error = $"Brush names are limited to {MaxNameLength} characters.";
                return false;
            }

            if (input.Tip != null)
            {
                if (input.TipWidth is < 1 or > MaxTipSide || input.TipHeight is < 1 or > MaxTipSide)
                {
                    error = $"Brush tips must be between 1 and {MaxTipSide} pixels per side.";
                    return false;
                }
                if ((long)input.TipWidth * input.TipHeight != input.Tip.Length)
                {
                    error = "The brush tip data does not match its dimensions.";
                    return false;
                }
            }
            else if (input.TipWidth != 0 || input.TipHeight != 0)
            {
                error = "Brush tip dimensions require tip pixel data.";
                return false;
            }

            normalized = input with
            {
                Name = name,
                Grain = Clamp(input.Grain, 0, 1),
                Scatter = Clamp(input.Scatter, 0, 3),
                Rotation = Clamp(input.Rotation, -360, 360),
                RotationJitter = Clamp(input.RotationJitter, 0, 360),
                TextureScale = Clamp(input.TextureScale, .2f, 20),
                WetMix = Clamp(input.WetMix, 0, 1),
                Taper = Clamp(input.Taper, 0, 1),
                Stabilization = Clamp(input.Stabilization, 0, .95f),
                DefaultHardness = Math.Clamp(input.DefaultHardness, -1, 100),
                DefaultSize = Clamp(input.DefaultSize, 0, 500),
                DefaultSpacing = Math.Clamp(input.DefaultSpacing, 0, 400),
                Opacity = Clamp(input.Opacity, 0, 1),
            };
            return true;
        }

        internal static bool IsBrushFileError(Exception error) =>
            error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                or NotSupportedException or InvalidOperationException or ArgumentException or FormatException;

        private static float Clamp(float value, float min, float max) =>
            Math.Clamp(float.IsFinite(value) ? value : 0, min, max);

        private static string SafeFileToken(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var builder = new StringBuilder(name.Length);
            foreach (char character in name.Trim())
                builder.Append(character is '/' or '\\' or ':' || Array.IndexOf(invalid, character) >= 0 ||
                    char.IsControl(character) ? '_' : character);
            string token = builder.ToString().Trim(' ', '.');
            if (token.Length == 0) token = "brush";
            return token.Length > 64 ? token.Substring(0, 64) : token;
        }
    }

    /// <summary>Values collected by the ported Brush dynamics dialog, expressed like WinForms.</summary>
    public sealed record BrushDynamicsValues(
        string Name, double GrainPercent, double ScatterPercent, double Rotation, double RotationJitter,
        bool FollowStroke, double TextureScale, double WetMixPercent, double TaperPercent,
        bool DualColor, double StabilizationPercent, double OpacityPercent, double SpacingPercent)
    {
        public static BrushDynamicsValues From(BrushPreset brush, double spacingPercent) => new(
            brush.Name, brush.Grain * 100, brush.Scatter * 100, brush.Rotation, brush.RotationJitter,
            brush.FollowStroke, brush.TextureScale, brush.WetMix * 100, brush.Taper * 100,
            brush.DualColor, brush.Stabilization * 100, brush.Opacity * 100,
            Math.Clamp(spacingPercent, 1, 400));
    }

    /// <summary>Builds a dynamics editor without showing it so callers can drive the result.</summary>
    internal sealed class BrushDynamicsDialog
    {
        private readonly Func<BrushDynamicsValues> read;

        internal BrushDynamicsDialog(Window window, Button apply, Func<BrushDynamicsValues> read)
        {
            Window = window;
            Apply = apply;
            this.read = read;
        }

        public Window Window { get; }
        public Button Apply { get; }
        public bool Accepted { get; private set; }

        public BrushDynamicsValues ReadValues() => read();

        internal void Accept() => Accepted = true;
    }

    public sealed partial class MainWindow
    {
        private readonly List<BrushPreset> customBrushPresets = new();
        private bool customBrushPresetsLoaded;
        private CustomBrushLibrary customBrushStore;

        /// <summary>Current brush preset, including an imported or edited custom brush.</summary>
        public BrushPreset CurrentBrush => brushPreset;

        /// <summary>
        /// Store used for persisted custom brushes. Assign before or after construction to
        /// redirect the library (tests point it at a temporary folder).
        /// </summary>
        public CustomBrushLibrary CustomBrushStore
        {
            get => customBrushStore;
            set
            {
                customBrushStore = value;
                customBrushPresetsLoaded = false;
                customBrushPresets.Clear();
            }
        }

        /// <summary>Custom brushes currently known to the library, in name order.</summary>
        public IReadOnlyList<BrushPreset> CustomBrushPresets
        {
            get
            {
                EnsureCustomBrushPresetsLoaded();
                return customBrushPresets.ToArray();
            }
        }

        private CustomBrushLibrary EnsureCustomBrushStore() =>
            customBrushStore ??= CustomBrushLibrary.CreateDefault();

        private void EnsureCustomBrushPresetsLoaded()
        {
            if (customBrushPresetsLoaded) return;
            customBrushPresetsLoaded = true;
            customBrushPresets.Clear();
            if (EnsureCustomBrushStore() is { } store)
                customBrushPresets.AddRange(store.Load());
        }

        /// <summary>Reloads the custom set from disk; the brush pane can call this on switcheroo.</summary>
        public void ReloadCustomBrushLibrary()
        {
            customBrushPresetsLoaded = false;
            EnsureCustomBrushPresetsLoaded();
        }

        /// <summary>
        /// Makes a custom preset the active brush and pushes its defaults into the renderer.
        /// History is never touched: choosing a brush is not a document edit.
        /// </summary>
        public void SelectCustomBrushPreset(BrushPreset preset)
        {
            if (preset == null) return;
            brushPreset = preset;
            if (preset.DefaultHardness >= 0) brushHardness = preset.DefaultHardness;
            if (preset.DefaultSize >= .25f && this.FindControl<NumericUpDown>("BrushSize") is { } size)
                size.Value = Math.Clamp((decimal)preset.DefaultSize, size.Minimum, size.Maximum);
            OnBrushPresetSelected(preset);
            UpdateBrushDetails();
        }

        // ------------------------------------------------------------ import/export

        /// <summary>
        /// Imports a picked local brush file (JSON preset or raster tip). Size and image
        /// dimensions are rejected before pixels are decoded, and the imported brush is
        /// persisted to the per-user library before becoming the active brush.
        /// </summary>
        public bool TryImportBrushFile(string path, out string error)
        {
            error = null;
            if (!CustomBrushImport.TryLoad(path, out var preset, out error)) return false;
            RememberCustomBrush(preset);
            PersistCustomBrush(preset);
            SelectCustomBrushPreset(preset);
            return true;
        }

        /// <summary>Writes one preset as JSON to an explicitly chosen local path.</summary>
        public bool TryExportBrushFile(BrushPreset preset, string path, out string error)
        {
            error = null;
            if (!CustomBrushLibrary.TryValidate(preset, out var normalized, out error)) return false;
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            {
                error = "Choose a destination file on this computer.";
                return false;
            }

            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                error = "Choose an existing folder.";
                return false;
            }
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)) path += ".json";

            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                normalized.Save(temp);
                File.Move(temp, path, overwrite: true);
                return true;
            }
            catch (Exception exception) when (CustomBrushLibrary.IsBrushFileError(exception))
            {
                error = exception.Message;
                return false;
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        /// <summary>Native picker wrapper for importing one brush preset or tip image.</summary>
        public async Task ImportBrushPresetAsync()
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import tip or brush preset",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Brush preset or tip")
                    {
                        Patterns = new[] { "*.json", "*.png", "*.bmp", "*.gif" },
                    },
                    new FilePickerFileType("All files") { Patterns = new[] { "*" } },
                },
            });
            if (files.Count == 0 || windowClosed) return;

            using var file = files[0];
            string path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                await Dialogs.Info(this, "Could not load brush", "Choose a brush file stored on this computer.");
                return;
            }
            if (!windowClosed && !TryImportBrushFile(path, out string error))
                await Dialogs.Info(this, "Could not load brush", error);
        }

        /// <summary>Native picker wrapper for exporting the active (or supplied) brush as JSON.</summary>
        public async Task ExportBrushPresetAsync(BrushPreset preset = null)
        {
            var brush = preset ?? brushPreset;
            if (brush == null) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export brush preset",
                SuggestedFileName = SafeFileName(brush.Name),
                DefaultExtension = "json",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("GMPDT brush preset") { Patterns = new[] { "*.json" } },
                },
            });
            if (file == null || windowClosed) return;

            string path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                await Dialogs.Info(this, "Could not save brush", "Choose a location on this computer.");
                return;
            }
            if (!windowClosed && !TryExportBrushFile(brush, path, out string error))
                await Dialogs.Info(this, "Could not save brush", error);
        }

        // ------------------------------------------------------------ editing

        /// <summary>
        /// Ports the WinForms Brush dynamics transform. The tip and seed are preserved; only
        /// the editable dynamics (and spacing) change, using the original clamping.
        /// </summary>
        public static BrushPreset ComposeBrushDynamics(BrushPreset source, BrushDynamicsValues values)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (values == null) throw new ArgumentNullException(nameof(values));

            string name = string.IsNullOrWhiteSpace(values.Name) ? source.Name : values.Name.Trim();
            if (name.Length > CustomBrushLibrary.MaxNameLength)
                name = name.Substring(0, CustomBrushLibrary.MaxNameLength);

            return source with
            {
                Name = name,
                Grain = ClampPercent(values.GrainPercent, 0, 1),
                Scatter = ClampPercent(values.ScatterPercent, 0, 3),
                Rotation = Clamp(values.Rotation, -360, 360),
                RotationJitter = Clamp(values.RotationJitter, 0, 360),
                FollowStroke = values.FollowStroke,
                TextureScale = Clamp(values.TextureScale, .2f, 20),
                WetMix = ClampPercent(values.WetMixPercent, 0, 1),
                Taper = ClampPercent(values.TaperPercent, 0, 1),
                DualColor = values.DualColor,
                Stabilization = ClampPercent(values.StabilizationPercent, 0, .95f),
                Opacity = ClampPercent(values.OpacityPercent, 0, 1),
                DefaultSpacing = (int)Math.Clamp(values.SpacingPercent, 1, 400),
            };
        }

        /// <summary>Applies edited dynamics, stores the result as a custom brush, and selects it.</summary>
        public BrushPreset ApplyBrushDynamics(BrushPreset source, BrushDynamicsValues values)
        {
            var edited = ComposeBrushDynamics(source, values);
            RememberCustomBrush(edited);
            PersistCustomBrush(edited);
            SelectCustomBrushPreset(edited);
            return edited;
        }

        /// <summary>Shows the ported Brush dynamics dialog; returns null when cancelled.</summary>
        public async Task<BrushPreset> EditBrushDynamicsAsync(BrushPreset brush = null)
        {
            brush ??= brushPreset;
            if (brush == null) return null;

            var dialog = CreateBrushDynamicsDialog(brush, BrushDynamicsValues.From(
                brush, Math.Max(1, brush.DefaultSpacing)));
            await dialog.Window.ShowDialog(this);
            return dialog.Accepted ? ApplyBrushDynamics(brush, dialog.ReadValues()) : null;
        }

        internal BrushDynamicsDialog CreateBrushDynamicsDialog(BrushPreset brush, BrushDynamicsValues values)
        {
            var window = new Window
            {
                Title = "Brush dynamics",
                Width = 420,
                Height = 620,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };

            var name = new TextBox { Text = values.Name, MaxLength = CustomBrushLibrary.MaxNameLength };
            AutomationProperties.SetName(name, "Name");
            var grain = Number(values.GrainPercent, 0, 100, "Grain %");
            var scatter = Number(values.ScatterPercent, 0, 300, "Scatter %");
            var rotation = Number(values.Rotation, -360, 360, "Rotation °");
            var jitter = Number(values.RotationJitter, 0, 360, "Rotation jitter °");
            var follow = new CheckBox { Content = "Follow stroke", IsChecked = values.FollowStroke };
            var scale = Number(values.TextureScale, .2m, 20, "Texture scale", decimals: 1);
            var mix = Number(values.WetMixPercent, 0, 100, "Wet mix %");
            var taper = Number(values.TaperPercent, 0, 100, "Start taper %");
            var dual = new CheckBox { Content = "Use both colors", IsChecked = values.DualColor };
            var stabilize = Number(values.StabilizationPercent, 0, 95, "Stabilization %");
            var opacity = Number(values.OpacityPercent, 0, 100, "Stroke opacity %");
            var spacing = Number(values.SpacingPercent, 1, 400, "Preset spacing %");

            var stack = new StackPanel { Spacing = 8, Margin = new Thickness(18) };
            stack.Children.Add(Label("Name"));
            stack.Children.Add(name);
            stack.Children.Add(Label("Grain %"));
            stack.Children.Add(grain);
            stack.Children.Add(Label("Scatter %"));
            stack.Children.Add(scatter);
            stack.Children.Add(Label("Rotation °"));
            stack.Children.Add(rotation);
            stack.Children.Add(Label("Rotation jitter °"));
            stack.Children.Add(jitter);
            stack.Children.Add(follow);
            stack.Children.Add(Label("Texture scale"));
            stack.Children.Add(scale);
            stack.Children.Add(Label("Wet mix %"));
            stack.Children.Add(mix);
            stack.Children.Add(Label("Start taper %"));
            stack.Children.Add(taper);
            stack.Children.Add(dual);
            stack.Children.Add(Label("Stabilization %"));
            stack.Children.Add(stabilize);
            stack.Children.Add(Label("Stroke opacity %"));
            stack.Children.Add(opacity);
            stack.Children.Add(Label("Preset spacing %"));
            stack.Children.Add(spacing);

            var ok = new Button { Content = "OK", MinWidth = 84, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center };
            var cancel = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Thickness(0, 8, 0, 0),
                Children = { cancel, ok },
            };
            stack.Children.Add(buttons);
            window.Content = new ScrollViewer { Content = stack };

            BrushDynamicsValues Read() => new(
                name.Text ?? string.Empty,
                (double)(grain.Value ?? 0), (double)(scatter.Value ?? 0),
                (double)(rotation.Value ?? 0), (double)(jitter.Value ?? 0),
                follow.IsChecked == true, (double)(scale.Value ?? 1),
                (double)(mix.Value ?? 0), (double)(taper.Value ?? 0),
                dual.IsChecked == true, (double)(stabilize.Value ?? 0),
                (double)(opacity.Value ?? 100), (double)(spacing.Value ?? 1));

            var dialog = new BrushDynamicsDialog(window, ok, Read);
            ok.Click += (_, _) => { dialog.Accept(); window.Close(); };
            cancel.Click += (_, _) => window.Close();
            return dialog;
        }

        // ------------------------------------------------------------ helpers

        private void RememberCustomBrush(BrushPreset preset)
        {
            EnsureCustomBrushPresetsLoaded();
            int index = customBrushPresets.FindIndex(candidate =>
                string.Equals(candidate.Name, preset.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) customBrushPresets[index] = preset;
            else customBrushPresets.Add(preset);
        }

        private void PersistCustomBrush(BrushPreset preset)
        {
            if (EnsureCustomBrushStore() is not { } store) return;
            try
            {
                store.Save(preset);
            }
            catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
            {
                System.Diagnostics.Trace.WriteLine(error);
            }
        }

        private static TextBlock Label(string text) => new() { Text = text, FontSize = 12 };

        private static NumericUpDown Number(double value, decimal minimum, decimal maximum, string name, int decimals = 0)
        {
            var control = new NumericUpDown
            {
                Minimum = minimum,
                Maximum = maximum,
                Value = Math.Clamp((decimal)value, minimum, maximum),
                Increment = decimals > 0 ? 0.1m : 1,
                FormatString = decimals > 0 ? "0.0" : "0",
            };
            AutomationProperties.SetName(control, name);
            return control;
        }

        private static float Clamp(double value, float min, float max) =>
            Math.Clamp(double.IsFinite(value) ? (float)value : 0, min, max);

        private static float ClampPercent(double percent, float min, float max) =>
            Clamp(percent / 100, min, max);
    }

    /// <summary>
    /// Local brush intake shared by the importer. It rejects wrong, missing, empty, oversized
    /// and malformed files before any pixels are decoded, then delegates the actual load to
    /// <see cref="BrushPreset.Load"/> for the existing tip conversion.
    /// </summary>
    internal static class CustomBrushImport
    {
        internal const int MaxSourceSide = 4096;
        internal const long MaxSourcePixels = 4096L * 4096L;

        internal static bool TryLoad(string path, out BrushPreset preset, out string error)
        {
            preset = null;
            error = null;

            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            {
                error = "Choose a brush file stored on this computer.";
                return false;
            }
            if (!File.Exists(path))
            {
                error = "The brush file no longer exists.";
                return false;
            }

            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".json" or ".png" or ".bmp" or ".gif"))
            {
                error = "Choose a .json brush preset or a .png, .bmp, or .gif tip image.";
                return false;
            }

            long length;
            try
            {
                length = new FileInfo(path).Length;
            }
            catch (Exception exception) when (CustomBrushLibrary.IsBrushFileError(exception))
            {
                error = exception.Message;
                return false;
            }
            if (length <= 0)
            {
                error = "The brush file is empty.";
                return false;
            }
            if (length > CustomBrushLibrary.MaxPresetBytes)
            {
                error = "The brush file is too large.";
                return false;
            }

            if (extension != ".json" && !TryReadImageSize(path, out error)) return false;

            try
            {
                var loaded = BrushPreset.Load(path);
                if (!CustomBrushLibrary.TryValidate(loaded, out preset, out error)) return false;
                return true;
            }
            catch (Exception exception) when (CustomBrushLibrary.IsBrushFileError(exception))
            {
                error = exception.Message;
                return false;
            }
        }

        private static bool TryReadImageSize(string path, out string error)
        {
            error = null;
            try
            {
                using var stream = File.OpenRead(path);
                using var codec = SKCodec.Create(stream);
                if (codec == null)
                {
                    error = "The tip image is not a supported raster image.";
                    return false;
                }
                int width = codec.Info.Width, height = codec.Info.Height;
                if (width <= 0 || height <= 0 || width > MaxSourceSide || height > MaxSourceSide ||
                    (long)width * height > MaxSourcePixels)
                {
                    error = "The tip image dimensions are too large.";
                    return false;
                }
                return true;
            }
            catch (Exception exception) when (CustomBrushLibrary.IsBrushFileError(exception))
            {
                error = exception.Message;
                return false;
            }
        }
    }
}
