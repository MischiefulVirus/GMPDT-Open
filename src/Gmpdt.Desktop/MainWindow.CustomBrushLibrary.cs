// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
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

            string existing = FindCatalogPaths(normalized.Name).FirstOrDefault();
            if (existing == null) SaveCatalogCopy(normalized);
            else WritePreset(normalized, existing, overwrite: true);
            return normalized;
        }

        // Do not derive a path from imported names. Independent names containing filename
        // characters or common prefixes must not overwrite each other.
        internal string SaveCatalogCopy(BrushPreset preset)
        {
            string target = Path.Combine(Folder, $"brush-{Guid.NewGuid():N}.json");
            WritePreset(preset, target, overwrite: false);
            return target;
        }

        internal void DeleteCatalogPreset(string name)
        {
            foreach (string file in FindCatalogPaths(name)) File.Delete(file);
        }

        private IEnumerable<string> FindCatalogPaths(string name)
        {
            if (!Directory.Exists(Folder)) yield break;
            foreach (string path in Directory.EnumerateFiles(Folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                bool match;
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                    var loaded = BrushPreset.Load(path);
                    match = StringComparer.OrdinalIgnoreCase.Equals(name, loaded.Name.Trim());
                }
                catch (Exception error) when (IsBrushFileError(error)) { continue; }
                if (match) yield return path;
            }
        }

        private void WritePreset(BrushPreset preset, string target, bool overwrite)
        {
            Directory.CreateDirectory(Folder);
            string temp = Path.Combine(Folder, $".gmpdt-brush-{Guid.NewGuid():N}.tmp");
            try
            {
                preset.Save(temp);
                File.Move(temp, target, overwrite);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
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
                a.Opacity != b.Opacity || !BrushAdvancedSettings.Equivalent(a.Advanced, b.Advanced) ||
                a.MaterialOrder != b.MaterialOrder || a.ProceduralScript != b.ProceduralScript) return false;
            if (a.Tip is null || b.Tip is null)
            {
                if (a.Tip is not null || b.Tip is not null) return false;
            }
            else if (!a.Tip.SequenceEqual(b.Tip)) return false;
            if (a.Materials is null || b.Materials is null) return a.Materials is null && b.Materials is null;
            return a.Materials.Length == b.Materials.Length && a.Materials.Zip(b.Materials).All(pair =>
                pair.First.Width == pair.Second.Width && pair.First.Height == pair.Second.Height &&
                pair.First.Tint == pair.Second.Tint && pair.First.VectorTip == pair.Second.VectorTip && pair.First.Rgba.SequenceEqual(pair.Second.Rgba));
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
            if (name.Length == 0 || name.Any(char.IsControl))
            {
                error = "The brush needs a name without control characters.";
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

            if (!BrushProceduralProgram.TryCompile(input.ProceduralScript, out var procedural, out error)) return false;

            BrushMaterial[] materials;
            BrushAdvancedSettings advanced;
            try
            {
                materials = BrushMaterial.Validate(input.Materials);
                advanced = input.Advanced?.Normalize();
            }
            catch (InvalidDataException exception) { error = exception.Message; return false; }

            normalized = input with
            {
                Name = name,
                ProceduralScript = procedural == null ? null : input.ProceduralScript.Trim(),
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
                Advanced = advanced,
                Materials = materials,
                MaterialOrder = Enum.IsDefined(input.MaterialOrder) ? input.MaterialOrder : BrushMaterialOrder.Sequential,
            };
            return true;
        }

        internal static bool IsBrushFileError(Exception error) =>
            error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                or NotSupportedException or InvalidOperationException or ArgumentException or FormatException;

        private static float Clamp(float value, float min, float max) =>
            Math.Clamp(float.IsFinite(value) ? value : 0, min, max);


    }

    /// <summary>Values collected by the ported Brush dynamics dialog, expressed like WinForms.</summary>
    public sealed record BrushDynamicsValues(
        string Name, double GrainPercent, double ScatterPercent, double Rotation, double RotationJitter,
        bool FollowStroke, double TextureScale, double WetMixPercent, double TaperPercent,
        bool DualColor, double StabilizationPercent, double OpacityPercent, double SpacingPercent,
        double? DefaultSize = null, double? DefaultHardness = null,
        BrushAdvancedSettings Advanced = null, bool EditAdvanced = false,
        BrushMaterial[] Materials = null, BrushMaterialOrder MaterialOrder = BrushMaterialOrder.Sequential, bool EditMaterials = false)
    {
        public string ProceduralScript { get; init; }
        public bool EditProceduralScript { get; init; }
        public static BrushDynamicsValues From(BrushPreset brush, double spacingPercent) => new(
            brush.Name, brush.Grain * 100, brush.Scatter * 100, brush.Rotation, brush.RotationJitter,
            brush.FollowStroke, brush.TextureScale, brush.WetMix * 100, brush.Taper * 100,
            brush.DualColor, brush.Stabilization * 100, brush.Opacity * 100,
            Math.Clamp(spacingPercent, 1, 400), brush.DefaultSize, brush.DefaultHardness, brush.Advanced, Materials: brush.Materials, MaterialOrder: brush.MaterialOrder);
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
                brushCatalog = null;
                brushFavorites = null;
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
        /// Imports a picked local brush file (JSON preset, raster tip, or a sampled ABR set). Size and image
        /// dimensions are rejected before pixels are decoded, and the imported brush is
        /// persisted to the per-user library before becoming the active brush.
        /// </summary>
        public bool TryImportBrushFile(string path, out string error)
        {
            error = null;
            if (IsAbrBrushFile(path))
            {
                try { ActivateAbrTips(SaveAbrTips(path, RequireBrushLibrary())); return true; }
                catch (Exception exception) when (CustomBrushLibrary.IsBrushFileError(exception))
                { error = exception.Message; return false; }
            }
            if (!CustomBrushImport.TryLoad(path, out var preset, out error)) return false;
            BrushPreset imported;
            try
            {
                imported = SaveNewCustomBrush(RequireBrushLibrary(), preset, "import");
            }
            catch (Exception exception) when (CustomBrushLibrary.IsBrushFileError(exception))
            {
                error = "Could not save the imported brush to your library: " + exception.Message;
                return false;
            }
            RememberCustomBrush(imported);
            SelectCustomBrushPreset(imported);
            return true;
        }

        /// <summary>Writes one preset as JSON to an explicitly chosen local path.</summary>
        public bool TryExportBrushFile(BrushPreset preset, string path, out string error) =>
            TryExportBrushFile(preset, path, overwrite: true, out error);

        private bool TryExportBrushFile(BrushPreset preset, string path, bool overwrite, out string error)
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
            path = CompleteBrushExportPath(path);

            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                normalized.Save(temp);
                File.Move(temp, path, overwrite);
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

        private static string CompleteBrushExportPath(string path) =>
            Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ? path : path + ".json";

        /// <summary>Native picker wrapper for importing one brush preset or tip image.</summary>
        public async Task ImportBrushPresetAsync()
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import brush preset or sampled tips",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Brush preset or tip")
                    {
                        Patterns = new[] { "*.json", "*.png", "*.bmp", "*.gif", "*.abr", "*.ABR" },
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
            if (IsAbrBrushFile(path))
            {
                if (!windowClosed) await ImportPickedAbrFileAsync(path);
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
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export brush preset",
                ShowOverwritePrompt = false,
                SuggestedFileName = SafeFileName(brush.Name),
                DefaultExtension = "json",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("GMPDT brush preset") { Patterns = new[] { "*.json" } },
                },
            });
            if (file == null || windowClosed) return;
            await ExportPickedBrushPresetAsync(brush, file.TryGetLocalPath());
        }

        internal async Task ExportPickedBrushPresetAsync(BrushPreset brush, string path)
        {
            if (windowClosed) return;
            if (string.IsNullOrEmpty(path))
            {
                await Dialogs.Info(this, "Could not save brush", "Choose a location on this computer.");
                return;
            }
            // The filename approved in the picker may not include the .json suffix yet.
            path = CompleteBrushExportPath(path);
            bool overwrite = File.Exists(path);
            if (overwrite && !await Dialogs.Confirm(this, "Replace existing brush preset?",
                $"Replace {Path.GetFileName(path)} with the exported brush preset?")) return;

            if (!windowClosed && !TryExportBrushFile(brush, path, overwrite, out string error))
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
                ProceduralScript = values.EditProceduralScript ? values.ProceduralScript : source.ProceduralScript,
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
                DefaultSize = values.DefaultSize is { } size ? Clamp(size, 0, 500) : source.DefaultSize,
                DefaultHardness = values.DefaultHardness is { } hardness ? (int)Clamp(hardness, -1, 100) : source.DefaultHardness,
                Advanced = values.EditAdvanced ? values.Advanced?.Normalize() : source.Advanced,
                Materials = values.EditMaterials ? BrushMaterial.Validate(values.Materials) : source.Materials,
                MaterialOrder = values.EditMaterials && Enum.IsDefined(values.MaterialOrder) ? values.MaterialOrder : source.MaterialOrder,
            };
        }

        /// <summary>Applies edited dynamics, stores the result as a custom brush, and selects it.</summary>
        public BrushPreset ApplyBrushDynamics(BrushPreset source, BrushDynamicsValues values)
        {
            var edited = ComposeBrushDynamics(source, values);
            var store = RequireBrushLibrary();
            // Only editing the selected custom brush under its own name may replace a file.
            // Editing a factory brush, or saving under a different name, makes a fresh copy.
            bool inPlace = StringComparer.OrdinalIgnoreCase.Equals(source.Name, edited.Name) &&
                CustomBrushPresets.Any(item => ReferenceEquals(item, source));
            var saved = inPlace ? store.Save(edited) : SaveNewCustomBrush(store, edited, "copy");
            RememberCustomBrush(saved);
            SelectCustomBrushPreset(saved);
            return saved;
        }

        /// <summary>Shows the ported Brush dynamics dialog; returns null when cancelled.</summary>
        public async Task<BrushPreset> EditBrushDynamicsAsync(BrushPreset brush = null)
        {
            brush ??= brushPreset;
            if (brush == null) return null;

            BrushPreset applied = null;
            var dialog = CreateBrushDynamicsDialog(brush, BrushDynamicsValues.From(
                brush, Math.Max(1, brush.DefaultSpacing)), values => applied = ApplyBrushDynamics(brush, values));
            await dialog.Window.ShowDialog(this);
            return applied;
        }

        internal BrushDynamicsDialog CreateBrushDynamicsDialog(BrushPreset brush, BrushDynamicsValues values,
            Action<BrushDynamicsValues> save = null)
        {
            var window = new Window
            {
                Title = "Brush Lab",
                Width = 810, Height = 685,
                MinWidth = 665, MinHeight = 485,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
            var baseControls = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0) };
            var tracked = new List<Control>();

            NumericUpDown Field(StackPanel panel, string label, double value, decimal low, decimal high, int decimals = 0)
            {
                var input = Number(value, low, high, label, decimals);
                if (decimals == 2) { input.Increment = .05m; input.FormatString = "0.00"; }
                panel.Children.Add(Label(label));
                panel.Children.Add(input);
                tracked.Add(input);
                return input;
            }

            CheckBox Switch(StackPanel panel, string label, bool value)
            {
                var input = new CheckBox { Content = label, IsChecked = value };
                AutomationProperties.SetName(input, label);
                panel.Children.Add(input);
                tracked.Add(input);
                return input;
            }

            ComboBox PressureMode(string label, bool? value, StackPanel panel)
            {
                var input = new ComboBox
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Items = { "Use app setting", "On", "Off" },
                    SelectedIndex = value == true ? 1 : value == false ? 2 : 0,
                };
                AutomationProperties.SetName(input, label);
                panel.Children.Add(Label(label));
                panel.Children.Add(input);
                tracked.Add(input);
                return input;
            }

            var name = new TextBox { Text = values.Name, MaxLength = CustomBrushLibrary.MaxNameLength };
            AutomationProperties.SetName(name, "Name");
            baseControls.Children.Add(Label("Name"));
            baseControls.Children.Add(name);
            var size = Field(baseControls, "Default size (0 keeps current)", values.DefaultSize ?? brush.DefaultSize, 0, 500, 2);
            var hard = Field(baseControls, "Default hardness (-1 keeps current)", values.DefaultHardness ?? brush.DefaultHardness, -1, 100);
            var grain = Field(baseControls, "Grain %", values.GrainPercent, 0, 100);
            var scatter = Field(baseControls, "Scatter %", values.ScatterPercent, 0, 300);
            var rotation = Field(baseControls, "Rotation °", values.Rotation, -360, 360);
            var jitter = Field(baseControls, "Rotation jitter °", values.RotationJitter, 0, 360);
            var follow = Switch(baseControls, "Follow stroke", values.FollowStroke);
            var scale = Field(baseControls, "Texture scale", values.TextureScale, .2m, 20, 1);
            var mix = Field(baseControls, "Wet mix %", values.WetMixPercent, 0, 100);
            var taper = Field(baseControls, "Start taper %", values.TaperPercent, 0, 100);
            var dual = Switch(baseControls, "Use both colors", values.DualColor);
            var stabilize = Field(baseControls, "Stabilization %", values.StabilizationPercent, 0, 95);
            var opacity = Field(baseControls, "Stroke opacity %", values.OpacityPercent, 0, 100);
            var spacing = Field(baseControls, "Preset spacing %", values.SpacingPercent, 1, 400);

            var advancedPanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 8, 0) };
            var enableAdvanced = Switch(advancedPanel, "Enable advanced dynamics for this preset", values.Advanced != null);
            var advancedSettings = new StackPanel { Spacing = 8, IsEnabled = values.Advanced != null };
            advancedPanel.Children.Add(advancedSettings);
            var existing = values.Advanced ?? new BrushAdvancedSettings();
            var pressureSize = PressureMode("Size by pressure", existing.PressureSize, advancedSettings);
            var pressureOpacity = PressureMode("Opacity by pressure", existing.PressureOpacity, advancedSettings);
            var curve = Field(advancedSettings, "Pressure curve (0 uses app setting)", existing.PressureCurve ?? 0, 0, 4, 2);
            var minWidth = Field(advancedSettings, "Minimum width %", existing.MinimumWidth * 100, 1, 100);
            var minOpacity = Field(advancedSettings, "Minimum opacity %", existing.MinimumOpacity * 100, 0, 100);
            var flow = Field(advancedSettings, "Flow per dab %", existing.Flow * 100, 0, 100);
            var wetSwitch = Switch(advancedSettings, "Carry wet pigment", existing.WetPigment != null);
            var wetControls = new StackPanel { Spacing = 8 };
            advancedSettings.Children.Add(wetControls);
            var wet = existing.WetPigment ?? new BrushWetPigment();
            var pickup = Field(wetControls, "Pigment pickup %", wet.Pickup * 100, 0, 100);
            var refill = Field(wetControls, "Pigment replenishment %", wet.Replenishment * 100, 0, 100);
            var load = Field(wetControls, "Fresh paint load %", wet.Load * 100, 0, 100);
            var dilution = Field(wetControls, "Water dilution %", wet.Dilution * 100, 0, 100);
            ToolTip.SetTip(wetSwitch, "Carry color from the active layer along each stroke. Not used by continuous ribbon tips.");
            ToolTip.SetTip(pickup, "How strongly the brush takes up existing paint.");
            ToolTip.SetTip(refill, "How quickly the brush returns to its fresh paint load as you move.");
            ToolTip.SetTip(load, "How much new paint the brush carries. Set to 0 to use only existing paint.");
            ToolTip.SetTip(dilution, "Thin the paint to create translucent washes.");
            var endTaper = Field(advancedSettings, "End taper %", existing.EndTaper * 100, 0, 100);
            var endLength = Field(advancedSettings, "End taper length (brush diameters)", existing.EndTaperLength, .25m, 12, 2);
            var inkPool = Switch(advancedSettings, "Ink pool on pause", existing.InkPool != null);
            var inkControls = new StackPanel { Spacing = 8, IsVisible = inkPool.IsChecked == true };
            advancedSettings.Children.Add(inkControls);
            var inkStrength = Field(inkControls, "Ink pool strength %", (existing.InkPool?.Strength ?? .6f) * 100, 0, 100);
            var inkDelay = Field(inkControls, "Ink pool delay (ms)", existing.InkPool?.DelayMilliseconds ?? 150, 50, 1200);
            ToolTip.SetTip(inkPool, "A held pointer widens a dry round stroke. Not used with wet pigment, patterns, overlays, scatter, outline, flow, scripts or guides.");
            var speedWidth = Field(advancedSettings, "Speed → width %", existing.SpeedWidth * 100, -100, 100);
            var speedOpacity = Field(advancedSettings, "Speed → opacity %", existing.SpeedOpacity * 100, -100, 100);
            var speedSpacing = Field(advancedSettings, "Speed → spacing %", existing.SpeedSpacing * 100, -100, 100);
            var scatterSize = Field(advancedSettings, "Scatter particle size %", existing.ScatterSize * 100, 10, 200);
            var scatterSizeJitter = Field(advancedSettings, "Scatter size variation %", existing.ScatterSizeJitter * 100, 0, 100);
            var stipple = Switch(advancedSettings, "Non-overlapping stipple", existing.NonOverlappingStipple);
            var hueJitter = Field(advancedSettings, "Hue variation ±°", existing.HueJitter, 0, 180, 1);
            ToolTip.SetTip(stipple, "Space out the base dabs so their footprints do not overlap during one stroke.");
            ToolTip.SetTip(hueJitter, "Shift each dab’s hue by a seeded amount up to this number of degrees.");
            var outline = Field(advancedSettings, "Outline width %", existing.Outline * 100, 0, 95);
            var swap = Switch(advancedSettings, "Swap outline and fill colors", existing.SwapOutlineColors);
            var materials = new BrushLabMaterialEditor(window, values.Materials, values.MaterialOrder,
                doc == null ? null : merged => BrushLabMaterialEditor.Capture(doc, merged));
            var materialSettings = new StackPanel { Spacing = 8, Children = { materials.Content } };
            var ribbon = Switch(materialSettings, "Roller / ribbon stroke", existing.RepeatRibbon);
            var ribbonMode = new ComboBox
            {
                Items = { "Repeat first tip", "Repeat all tips", "Draw one tile" },
                SelectedIndex = (int)existing.RibbonMode,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetName(ribbonMode, "Ribbon layout");
            materialSettings.Children.Add(new TextBlock { Text = "Ribbon layout" });
            materialSettings.Children.Add(ribbonMode);
            tracked.Add(ribbonMode);
            var ribbonScale = Field(materialSettings, "Ribbon repeat length ×", existing.RibbonRepeatScale, .25m, 4, 2);
            var ribbonHue = Field(materialSettings, "Ribbon hue shift °", existing.RibbonHue, -180, 180);
            var ribbonHueVariation = Field(materialSettings, "Ribbon hue variation ±°", existing.RibbonHueVariation, 0, 180);
            materialSettings.Children.Add(new TextBlock
            {
                Text = "Drag to lay material along the stroke. Repeat all and Draw one tile use the Tip order above. Ribbon ignores dab spacing, scatter, angle, flow, stipple and pigment carry.",
                TextWrapping = TextWrapping.Wrap,
            });
            var passes = new BrushLabPassEditor(window, existing.Passes);
            var texture = new BrushLabTextureEditor(window, existing.PaperTexture);
            var inputCurves = new BrushCurveEditor(existing.InputCurves);
            if (passes.Content is Expander expander) expander.IsExpanded = true;


            var proceduralEditor = new BrushProceduralEditor(values.EditProceduralScript ? values.ProceduralScript : brush.ProceduralScript);
            var scriptTab = new TabItem { Header = "Script", Content = proceduralEditor.Content };
            var tabs = new TabControl
            {
                Items =
                {
                    new TabItem { Header = "Brush", Content = new ScrollViewer { Content = baseControls } },
                    new TabItem { Header = "Dynamics", Content = new ScrollViewer { Content = advancedPanel } },
                    new TabItem { Header = "Materials", Content = new ScrollViewer { Content = materialSettings } },
                    new TabItem { Header = "Stroke passes", Content = new ScrollViewer { Content = passes.Content } },
                    new TabItem { Header = "Paper texture", Content = new ScrollViewer { Content = texture.Content } },
                    new TabItem { Header = "Response curves", Content = inputCurves.Content },
                    scriptTab,
                },
            };

            // Provide an unclipped keyboard-accessible route even in a narrow Brush Lab.
            var openScript = new Button { Content = "Edit brush script…" };
            openScript.Click += (_, _) => tabs.SelectedItem = scriptTab;
            baseControls.Children.Insert(0, openScript);

            var sample = new BrushLabSurface(440, 118, interactive: false);
            var pad = new BrushLabSurface(440, 176, interactive: true);
            var feedback = new StackPanel { Spacing = 8, Margin = new Thickness(10, 0, 0, 0) };
            feedback.Children.Add(new TextBlock { Text = "Live sample", FontWeight = FontWeight.SemiBold });
            feedback.Children.Add(sample);
            feedback.Children.Add(new TextBlock { Text = "The sample varies pressure and speed. Drawing here never edits your canvas.", TextWrapping = TextWrapping.Wrap });
            feedback.Children.Add(new TextBlock { Text = "Test pad", FontWeight = FontWeight.SemiBold });
            feedback.Children.Add(pad);
            var mousePressure = Field(feedback, "Mouse test pressure %", 100, 0, 100);
            mousePressure.ValueChanged += (_, _) => pad.MousePressure = (float)(mousePressure.Value ?? 100) / 100;
            var clear = new Button { Content = "Clear test pad" };
            clear.Click += (_, _) => pad.Clear();
            feedback.Children.Add(clear);
            var wetSwatches = new Button { Content = "Add test colors" };
            ToolTip.SetTip(wetSwatches, "Put two swatches on the test pad for trying pigment pickup.");
            wetSwatches.Click += (_, _) => pad.AddWetSwatches();
            feedback.Children.Add(wetSwatches);

            var ok = new Button { Content = "OK", MinWidth = 84, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center };
            var cancel = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { cancel, ok },
            };
            var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("290,*"), Children = { tabs } };
            var feedbackScroll = new ScrollViewer { Content = feedback };
            Grid.SetColumn(feedbackScroll, 1);
            layout.Children.Add(feedbackScroll);
            var saveError = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetName(saveError, "Brush save error");
            var footer = new StackPanel { Children = { saveError, buttons } };
            var frame = new DockPanel { Margin = new Thickness(16), LastChildFill = true, Children = { footer, layout } };
            DockPanel.SetDock(footer, Dock.Bottom);
            window.Content = frame;

            BrushDynamicsValues Read() => new(
                name.Text ?? string.Empty,
                (double)(grain.Value ?? 0), (double)(scatter.Value ?? 0), (double)(rotation.Value ?? 0), (double)(jitter.Value ?? 0),
                follow.IsChecked == true, (double)(scale.Value ?? 1), (double)(mix.Value ?? 0), (double)(taper.Value ?? 0),
                dual.IsChecked == true, (double)(stabilize.Value ?? 0), (double)(opacity.Value ?? 100), (double)(spacing.Value ?? 1),
                DefaultSize: (double)(size.Value ?? 0), DefaultHardness: (double)(hard.Value ?? -1),
                Advanced: enableAdvanced.IsChecked == true ? new BrushAdvancedSettings(
                    PressureSize: PressureValue(pressureSize), PressureOpacity: PressureValue(pressureOpacity),
                    PressureCurve: curve.Value is > 0 ? Math.Clamp((float)curve.Value.Value, .25f, 4f) : null,
                    MinimumWidth: Pct(minWidth), MinimumOpacity: Pct(minOpacity), Flow: Pct(flow, 100),
                    EndTaper: Pct(endTaper), EndTaperLength: (float)(endLength.Value ?? 2.5m),
                    SpeedWidth: Pct(speedWidth), SpeedOpacity: Pct(speedOpacity), SpeedSpacing: Pct(speedSpacing),
                    ScatterSize: Pct(scatterSize, 100), ScatterSizeJitter: Pct(scatterSizeJitter),
                    Outline: Pct(outline), SwapOutlineColors: swap.IsChecked == true, Passes: passes.Read(),
                    NonOverlappingStipple: stipple.IsChecked == true, HueJitter: (float)(hueJitter.Value ?? 0),
                    PaperTexture: texture.Read(), RepeatRibbon: ribbon.IsChecked == true,
                    RibbonRepeatScale: (float)(ribbonScale.Value ?? 1), InputCurves: inputCurves.Read())
                    {
                        RibbonMode = (BrushRibbonMode)Math.Clamp(ribbonMode.SelectedIndex, 0, 2),
                        RibbonHue = (float)(ribbonHue.Value ?? 0), RibbonHueVariation = (float)(ribbonHueVariation.Value ?? 0),
                        WetPigment = wetSwitch.IsChecked == true
                            ? new BrushWetPigment(Pct(pickup, 62), Pct(refill, 22), Pct(load, 100), Pct(dilution, 20)) : null,
                        InkPool = inkPool.IsChecked == true ? new BrushInkPool(Pct(inkStrength, 60), (int)(inkDelay.Value ?? 150)) : null,
                    } : null,
                EditAdvanced: true, Materials: materials.Read(), MaterialOrder: materials.Order, EditMaterials: true)
                { EditProceduralScript = true, ProceduralScript = proceduralEditor.Script };

            bool pending = false, closed = false;
            void Refresh()
            {
                if (closed) return;
                var preview = ComposeBrushDynamics(brush, Read());
                double previewSize = preview.DefaultSize > 0 ? preview.DefaultSize : Math.Clamp(brushSize, 1, 500);
                double previewHardness = preview.DefaultHardness >= 0 ? preview.DefaultHardness : brushHardness;
                sample.Configure(preview, penPressureSettings, previewSize, previewHardness);
                pad.Configure(preview, penPressureSettings, previewSize, previewHardness);
                wetSwatches.IsVisible = preview.Advanced?.WetPigment != null && wetSwitch.IsEnabled;
            }
            void QueueRefresh()
            {
                advancedSettings.IsEnabled = enableAdvanced.IsChecked == true;
                UpdateRibbonControls();
                if (pending || closed) return;
                pending = true;
                Dispatcher.UIThread.Post(() =>
                {
                    pending = false;
                    Refresh();
                }, DispatcherPriority.Background);
            }
            void UpdateRibbonControls()
            {
                ribbon.IsEnabled = materials.Read() is { Length: > 0 };
                bool continuous = ribbon.IsEnabled && enableAdvanced.IsChecked == true && ribbon.IsChecked == true;
                ribbonMode.IsEnabled = ribbonScale.IsEnabled = ribbonHue.IsEnabled = ribbonHueVariation.IsEnabled = continuous;
                stipple.IsEnabled = hueJitter.IsEnabled = flow.IsEnabled = !continuous;
                wetSwitch.IsEnabled = !continuous;
                wetControls.IsVisible = wetSwitch.IsChecked == true;
                wetControls.IsEnabled = !continuous;
                inkControls.IsVisible = inkPool.IsChecked == true;
            }
            proceduralEditor.Changed += () =>
            {
                ok.IsEnabled = proceduralEditor.Error == null;
                ToolTip.SetTip(ok, proceduralEditor.Error);
                QueueRefresh();
            };
            ok.IsEnabled = proceduralEditor.Error == null;
            materials.Changed += QueueRefresh;
            inputCurves.Changed += () =>
            {
                if (inputCurves.Read() != null) enableAdvanced.IsChecked = true;
                QueueRefresh();
            };
            ribbon.IsCheckedChanged += (_, _) =>
            {
                if (ribbon.IsChecked == true) enableAdvanced.IsChecked = true;
                QueueRefresh();
            };
            UpdateRibbonControls();
            texture.Changed += () =>
            {
                if (texture.Read() != null) enableAdvanced.IsChecked = true;
                QueueRefresh();
            };
            passes.Changed += () =>
            {
                if (passes.Read() is { Length: > 0 }) enableAdvanced.IsChecked = true;
                QueueRefresh();
            };
            foreach (var control in tracked)
                switch (control)
                {
                    case NumericUpDown number when control != mousePressure: number.ValueChanged += (_, _) => QueueRefresh(); break;
                    case CheckBox check: check.IsCheckedChanged += (_, _) => QueueRefresh(); break;
                    case ComboBox combo: combo.SelectionChanged += (_, _) => QueueRefresh(); break;
                }

            var dialog = new BrushDynamicsDialog(window, ok, Read);
            ok.Click += (_, _) =>
            {
                if (proceduralEditor.Error != null) return;
                try { save?.Invoke(Read()); }
                catch (Exception error) when (CustomBrushLibrary.IsBrushFileError(error))
                {
                    saveError.Text = "Could not save this brush. " + error.Message + " You can correct the problem and try again.";
                    saveError.IsVisible = true;
                    return;
                }
                dialog.Accept();
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            window.Closed += (_, _) => { closed = true; sample.Dispose(); pad.Dispose(); };
            Refresh();
            return dialog;

            static float Pct(NumericUpDown input, decimal fallback = 0) => (float)(input.Value ?? fallback) / 100;
            static bool? PressureValue(ComboBox combo) => combo.SelectedIndex == 1 ? true : combo.SelectedIndex == 2 ? false : null;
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

        private static BrushPreset SaveNewCustomBrush(CustomBrushLibrary store, BrushPreset preset, string suffix)
        {
            if (!CustomBrushLibrary.TryValidate(preset, out var normalized, out string error))
                throw new InvalidDataException(error);
            // Read the on-disk names too: another window can add brushes after this one opens.
            var names = store.Load().Concat(BrushPreset.Builtins).Concat(AnimeBrushPresets.All)
                .Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var copy = normalized with { Name = BrushCatalog.UniqueName(normalized.Name, names, suffix) };
            store.SaveCatalogCopy(copy);
            return copy;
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

        internal static bool TryReadImageSize(string path, out string error)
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
