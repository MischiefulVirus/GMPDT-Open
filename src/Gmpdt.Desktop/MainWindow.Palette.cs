// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SColor = System.Drawing.Color;

namespace PaintClone
{
    /// <summary>
    /// One swatch as exposed to callers. Keeps the exact ARGB value, including alpha,
    /// alongside the hex label the Windows reference shows in tooltips.
    /// </summary>
    public sealed record PaletteSwatchInfo(string Name, string Hex, uint Argb);

    /// <summary>
    /// Backing store for imported palettes. The default instance delegates to the shared
    /// <see cref="PaletteLibrary"/>; constructing one with a folder redirects imports to a
    /// separate directory so tests never touch the user's real palette library.
    /// </summary>
    public sealed class PaletteStore
    {
        private readonly bool shared;

        public PaletteStore(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException("A palette folder is required.", nameof(folder));
            Folder = Path.GetFullPath(folder);
        }

        private PaletteStore(string folder, bool shared) : this(folder)
        {
            this.shared = shared;
        }

        public string Folder { get; }

        public static PaletteStore CreateDefault() =>
            new(PaletteLibrary.ImportedDirectory, shared: true);

        internal IReadOnlyList<PalettePreset> LoadImported()
        {
            if (shared) return PaletteLibrary.LoadImported();

            var palettes = new List<PalettePreset>();
            if (!Directory.Exists(Folder)) return palettes;
            foreach (string path in Directory.EnumerateFiles(Folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var loaded = PaletteFiles.Load(path);
                    palettes.Add(new PalettePreset(
                        "imported:" + Path.GetFileNameWithoutExtension(path), loaded.Name, loaded.Colors,
                        "Imported palette", path, "Saved in the local GMPDT palette library."));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                    or JsonException or FormatException)
                {
                    System.Diagnostics.Trace.WriteLine(ex);
                }
            }
            return palettes.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal PalettePreset RememberImported(string name, Swatch[] colors)
        {
            if (shared) return PaletteLibrary.RememberImported(name, colors);
            if (colors.Length == 0) throw new InvalidOperationException("A palette must contain at least one color.");

            var imported = LoadImported();
            foreach (PalettePreset existing in imported)
            {
                if (existing.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                    && existing.Colors.Select(c => c.Color.ToArgb()).SequenceEqual(colors.Select(c => c.Color.ToArgb())))
                    return existing;
            }

            string uniqueName = name;
            int suffix = 2;
            while (imported.Any(p => p.Name.Equals(uniqueName, StringComparison.OrdinalIgnoreCase)))
                uniqueName = $"{name} ({suffix++})";

            Directory.CreateDirectory(Folder);
            string file = Guid.NewGuid().ToString("N") + ".json";
            string path = Path.Combine(Folder, file);
            PaletteFiles.Save(path, uniqueName, colors, true);
            return new PalettePreset(
                "imported:" + Path.GetFileNameWithoutExtension(file), uniqueName, colors,
                "Imported palette", path, "Saved in the local GMPDT palette library.");
        }
    }

    public sealed partial class MainWindow
    {

        private const int PalettePageSize = PaletteLibrary.PageSize;

        private readonly List<Swatch> paletteColors = new();
        private readonly List<Button> paletteSwatchButtons = new();
        private readonly List<(MenuItem Item, string Id)> palettePresetItems = new();

        private UniformGrid paletteGrid;
        private Button paletteButton;
        private Button palettePrevious;
        private Button paletteNext;
        private TextBlock paletteInfoText;
        private MenuFlyout paletteChooser;
        private PaletteStore paletteStore;

        private string paletteName = "Default";
        private string activePaletteId = "default";
        private int palettePage;
        private int paletteSelection = -1;

        /// <summary>Name shown by the palette row, matching the Windows chooser.</summary>
        public string PaletteName => paletteName;

        /// <summary>Stable id of the active preset, or null after appending/editing.</summary>
        public string PaletteId => activePaletteId;

        /// <summary>Zero-based index of the visible palette page.</summary>
        public int PalettePage => palettePage;

        /// <summary>Number of 12 x 4 pages needed for the active palette.</summary>
        public int PalettePageCount => Math.Max(1, (paletteColors.Count + PalettePageSize - 1) / PalettePageSize);

        /// <summary>All active swatches in user-visible order, including alpha.</summary>
        public IReadOnlyList<PaletteSwatchInfo> PaletteSwatches =>
            paletteColors.Select(swatch => new PaletteSwatchInfo(
                swatch.Name ?? "", PaletteFiles.Hex(swatch.Color), unchecked((uint)swatch.Color.ToArgb()))).ToArray();

        /// <summary>Current primary color as ARGB, including its alpha channel.</summary>
        public uint PrimaryArgb => unchecked((uint)primary.ToArgb());

        /// <summary>Current secondary color as ARGB, including its alpha channel.</summary>
        public uint SecondaryArgb => unchecked((uint)secondary.ToArgb());

        /// <summary>
        /// Store used for imported palettes. Assign before or after construction to redirect
        /// imports (tests point it at a temporary folder).
        /// </summary>
        public PaletteStore PaletteImportStore
        {
            get => paletteStore;
            set
            {
                paletteStore = value;
                if (paletteButton != null) RebuildPaletteChooser();
            }
        }

        private PaletteStore EnsurePaletteStore() => paletteStore ??= PaletteStore.CreateDefault();

        // ------------------------------------------------------------ setup
        private void InitializePalettePanel()
        {
            paletteGrid = this.FindControl<UniformGrid>("PaletteGrid");
            if (paletteGrid == null) return;
            paletteGrid.Columns = PaletteLibrary.PageColumns;
            paletteGrid.Rows = PaletteLibrary.PageRows;

            paletteColors.Clear();
            paletteColors.AddRange(PaletteLibrary.DefaultPalette.Colors);
            paletteName = PaletteLibrary.DefaultPalette.Name;
            activePaletteId = PaletteLibrary.DefaultPalette.Id;

            BuildPaletteRow();
            BuildPaletteChooser();
            RefreshPalettePage();
        }

        // Replaces the static icon/caption row with the functional palette button and the
        // previous/next page controls used by the Windows chooser.
        private void BuildPaletteRow()
        {
            var icon = this.FindControl<Image>("PaletteIcon");
            if (icon?.Parent is not StackPanel row) return;
            row.Children.Clear();

            paletteInfoText = new TextBlock
            {
                Text = "▾ " + paletteName,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.Parse("#D0D0D0")),
            };

            var buttonContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            buttonContent.Children.Add(new Image { Source = workspaceIcons["Palette"], Width = 16, Height = 16 });
            buttonContent.Children.Add(paletteInfoText);

            paletteButton = new Button
            {
                Content = buttonContent,
                Padding = new Thickness(4, 0, 6, 0),
                MinHeight = 25,
                CornerRadius = new CornerRadius(0),
                Background = new SolidColorBrush(Color.Parse("#1E1E1E")),
                BorderBrush = new SolidColorBrush(Color.Parse("#6E6E6E")),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(paletteButton, "Palette");
            ToolTip.SetTip(paletteButton, "Palette actions");

            palettePrevious = new Button
            {
                Content = "‹",
                Width = 25,
                Height = 25,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(palettePrevious, "Previous palette page");
            ToolTip.SetTip(palettePrevious, "Previous palette page");
            palettePrevious.Click += (_, _) => ChangePage(-1);

            paletteNext = new Button
            {
                Content = "›",
                Width = 25,
                Height = 25,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(paletteNext, "Next palette page");
            ToolTip.SetTip(paletteNext, "Next palette page");
            paletteNext.Click += (_, _) => ChangePage(1);

            row.Children.Add(paletteButton);
            row.Children.Add(palettePrevious);
            row.Children.Add(paletteNext);
        }

        // ------------------------------------------------------------ chooser menu
        private void BuildPaletteChooser() => RebuildPaletteChooser();

        private void RebuildPaletteChooser()
        {
            if (paletteButton == null) return;
            palettePresetItems.Clear();
            var items = new List<object> { CreatePresetItem(PaletteLibrary.DefaultPalette) };

            var professional = new MenuItem { Header = "Professional palettes", IsEnabled = PaletteLibrary.BuiltIns.Length > 0 };
            foreach (PalettePreset preset in PaletteLibrary.BuiltIns)
                professional.Items.Add(CreatePresetItem(preset));
            items.Add(professional);

            var fullSize = new MenuItem { Header = "Full-size palettes", IsEnabled = PaletteLibrary.FullSize.Length > 0 };
            foreach (PalettePreset preset in PaletteLibrary.FullSize)
                fullSize.Items.Add(CreatePresetItem(preset));
            items.Add(fullSize);

            var importedPresets = EnsurePaletteStore().LoadImported();
            var imported = new MenuItem { Header = "Imported palettes", IsEnabled = importedPresets.Count > 0 };
            if (importedPresets.Count == 0)
                imported.Items.Add(new MenuItem { Header = "No imported palettes yet", IsEnabled = false });
            else
                foreach (PalettePreset preset in importedPresets)
                    imported.Items.Add(CreatePresetItem(preset));
            items.Add(imported);

            items.Add(new Separator());
            items.Add(CreateActionItem("Import palette…", () => ImportPaletteAsync(append: false)));
            items.Add(CreateActionItem("Append swatches…", () => ImportPaletteAsync(append: true)));
            items.Add(CreateActionItem("Export palette…", ExportPaletteAsync));

            paletteChooser = new MenuFlyout
            {
                Placement = PlacementMode.BottomEdgeAlignedLeft,
                ItemsSource = items,
            };
            paletteButton.Flyout = paletteChooser;
            SyncPaletteChooserChecks();
        }

        private MenuItem CreatePresetItem(PalettePreset preset)
        {
            var colors = preset.Colors.Select(swatch => Color.FromUInt32(unchecked((uint)swatch.Color.ToArgb()))).ToArray();
            var item = new MenuItem
            {
                Header = preset.Name,
                HeaderTemplate = new FuncDataTemplate<string>((name, _) => OptionPreview.Row(name, OptionPreview.Palette(colors), nameTooltip: false)),
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = string.Equals(activePaletteId, preset.Id, StringComparison.Ordinal),
            };
            AutomationProperties.SetName(item, preset.Name);
            if (!string.IsNullOrWhiteSpace(preset.Description))
                ToolTip.SetTip(item, string.IsNullOrWhiteSpace(preset.Source)
                    ? preset.Description
                    : $"{preset.Description}\n{preset.Credit}: {preset.Source}");
            item.Click += (_, _) =>
            {
                SelectPreset(preset);
                SyncPaletteChooserChecks();
            };
            palettePresetItems.Add((item, preset.Id));
            return item;
        }

        private MenuItem CreateActionItem(string header, Func<System.Threading.Tasks.Task> action)
        {
            var item = new MenuItem { Header = header };
            AutomationProperties.SetName(item, header);
            item.Click += async (_, _) => await action();
            return item;
        }

        private void SyncPaletteChooserChecks()
        {
            foreach (var (item, id) in palettePresetItems)
                item.IsChecked = string.Equals(activePaletteId, id, StringComparison.Ordinal);
        }

        private void SelectPreset(PalettePreset preset) =>
            SetPalette(preset.Name, preset.Colors, append: false, preset.Id);

        // ------------------------------------------------------------ palette state
        private void SetPalette(string name, Swatch[] colors, bool append, string paletteId)
        {
            if ((append ? paletteColors.Count : 0) + colors.Length > PaletteFiles.MaxColors)
                throw new InvalidOperationException("The combined palette is too large.");

            if (!append)
            {
                paletteColors.Clear();
                paletteName = name;
                activePaletteId = paletteId;
            }
            else activePaletteId = null;

            paletteColors.AddRange(colors);
            paletteSelection = -1;
            palettePage = 0;
            RefreshPalettePage();
            SyncPaletteChooserChecks();
        }

        private void ChangePage(int delta)
        {
            palettePage = Math.Clamp(palettePage + delta, 0, PalettePageCount - 1);
            RefreshPalettePage();
        }

        private void RefreshPalettePage()
        {
            if (paletteGrid == null) return;
            palettePage = Math.Clamp(palettePage, 0, PalettePageCount - 1);

            paletteGrid.Children.Clear();
            paletteSwatchButtons.Clear();
            int start = palettePage * PalettePageSize;
            for (int slot = 0; slot < PalettePageSize && start + slot < paletteColors.Count; slot++)
            {
                int index = start + slot;
                var swatch = CreateSwatch(paletteColors[index].Color, index);
                paletteGrid.Children.Add(swatch);
                paletteSwatchButtons.Add(swatch);
            }

            if (paletteInfoText != null)
            {
                paletteInfoText.Text = PalettePageCount == 1
                    ? "▾ " + paletteName
                    : $"▾ {palettePage + 1}/{PalettePageCount}  {paletteName}";
                AutomationProperties.SetName(paletteInfoText,
                    $"{paletteName}, page {palettePage + 1} of {PalettePageCount}, {paletteColors.Count} colors");
            }
            if (palettePrevious != null) palettePrevious.IsEnabled = palettePage > 0;
            if (paletteNext != null) paletteNext.IsEnabled = palettePage < PalettePageCount - 1;

            UpdateSwatchSelection();
        }

        private Button CreateSwatch(SColor color, int index)
        {
            var swatch = new Button
            {
                Background = ToBrush(color),
                CornerRadius = new CornerRadius(0),
                Margin = new Thickness(0, 0, 2, 2),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Tag = index,
            };
            string label = PaletteFiles.Hex(color);
            AutomationProperties.SetName(swatch, label);
            ToolTip.SetTip(swatch, label);
            swatch.Click += (_, _) => UseSwatch(index, secondaryColor: false);
            swatch.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(swatch).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
                {
                    UseSwatch(index, secondaryColor: true);
                    e.Handled = true;
                }
            };
            return swatch;
        }

        private void UpdateSwatchSelection()
        {
            foreach (var swatch in paletteSwatchButtons)
            {
                bool selected = swatch.Tag is int index && index == paletteSelection;
                swatch.BorderThickness = new Thickness(selected ? 2 : 1);
                swatch.BorderBrush = new SolidColorBrush(selected ? Color.Parse("#FFFFFF") : Color.Parse("#3A3A3A"));
            }
        }

        private void UseSwatch(int index, bool secondaryColor)
        {
            if ((uint)index >= (uint)paletteColors.Count) return;
            paletteSelection = index;
            int targetPage = index / PalettePageSize;
            if (targetPage != palettePage)
            {
                palettePage = targetPage;
                RefreshPalettePage();
            }
            else UpdateSwatchSelection();

            SColor color = paletteColors[index].Color;
            if (secondaryColor) secondary = color;
            else primary = color;
            UpdateSwatches();
            view.Focus();
        }

        /// <summary>Applies a palette swatch as primary or secondary, used by tests and automation.</summary>
        public void UsePaletteSwatch(int index, bool secondaryColor) => UseSwatch(index, secondaryColor);

        // ------------------------------------------------------------ import/export
        private async System.Threading.Tasks.Task ImportPaletteAsync(bool append)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = append ? "Append Swatches" : "Import Palette",
                AllowMultiple = false,
                FileTypeFilter = PalettePickerTypes(PaletteFiles.ImportFilter),
            });
            if (files.Count == 0) return;

            string path = files[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                await Dialogs.Info(this, "Could not import palette", "Choose a palette file stored on this computer.");
                return;
            }
            if (!TryImportPaletteFile(path, append, out string error))
                await Dialogs.Info(this, "Could not import palette", error);
        }

        /// <summary>
        /// Loads a local palette file through the shared parser and remembers it in the
        /// imported library. The current palette is left untouched when anything fails.
        /// </summary>
        public bool TryImportPaletteFile(string path, bool append, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
            {
                error = "Choose a palette file stored on this computer.";
                return false;
            }
            if (!File.Exists(path))
            {
                error = "The palette file no longer exists.";
                return false;
            }

            try
            {
                var loaded = PaletteFiles.Load(path);
                if ((append ? paletteColors.Count : 0) + loaded.Colors.Length > PaletteFiles.MaxColors)
                {
                    error = "The combined palette is too large.";
                    return false;
                }

                var imported = EnsurePaletteStore().RememberImported(loaded.Name, loaded.Colors);
                SetPalette(imported.Name, loaded.Colors, append, append ? null : imported.Id);
                RebuildPaletteChooser();
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                or JsonException or FormatException or InvalidOperationException or ArgumentException)
            {
                error = ex.Message;
                return false;
            }
        }

        private async System.Threading.Tasks.Task ExportPaletteAsync()
        {
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Palette",
                // The app may add .json after the picker closes. Ask about the final path.
                ShowOverwritePrompt = false,
                SuggestedFileName = string.IsNullOrWhiteSpace(paletteName) ? "Palette" : paletteName,
                DefaultExtension = "json",
                FileTypeChoices = PalettePickerTypes(PaletteFiles.ExportFilter),
            });
            if (file == null) return;
            await ExportPickedPaletteAsync(file.TryGetLocalPath());
        }

        internal async System.Threading.Tasks.Task ExportPickedPaletteAsync(string path)
        {
            if (windowClosed) return;
            if (string.IsNullOrEmpty(path))
            {
                await Dialogs.Info(this, "Could not export palette", "Choose a location on this computer.");
                return;
            }
            if (string.IsNullOrEmpty(Path.GetExtension(path))) path += ".json";
            // A target that appears only after this check was never approved for replacement.
            bool overwrite = File.Exists(path);
            if (overwrite && !await Dialogs.Confirm(this, "Replace existing palette?",
                $"Replace {Path.GetFileName(path)} with the exported palette?")) return;
            if (windowClosed) return;

            if (!TryExportPalette(path, overwrite, out string error))
                await Dialogs.Info(this, "Could not export palette", error);
            else
                this.FindControl<TextBlock>("StatusLeft").Text = "Exported " + Path.GetFileName(path);
        }

        /// <summary>Writes the active palette to a local path using the shared encoders.</summary>
        public bool TryExportPalette(string path, out string error) =>
            TryExportPalette(path, overwrite: true, out error);

        private bool TryExportPalette(string path, bool overwrite, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
            {
                error = "Choose a location on this computer.";
                return false;
            }

            try
            {
                PaletteFiles.Save(path, paletteName, paletteColors, overwrite);
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException)
            {
                error = ex.Message;
                return false;
            }
        }

        private static FilePickerFileType[] PalettePickerTypes(string filter)
        {
            // The shared filters use the "description|patterns|..." shape used by WinForms.
            string[] parts = filter.Split('|');
            var types = new List<FilePickerFileType>();
            for (int i = 0; i + 1 < parts.Length; i += 2)
                types.Add(new FilePickerFileType(parts[i]) { Patterns = parts[i + 1].Split(';') });
            return types.ToArray();
        }
    }
}
