using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;

namespace PaintClone
{
    internal enum ThemeColor
    {
        Window, Surface, Raised, Canvas, Border, Text, Muted, Accent, Selection
    }

    internal sealed class ThemePalette
    {
        public static IReadOnlyList<ThemeColor> Roles { get; } = Array.AsReadOnly(Enum.GetValues<ThemeColor>());
        public static ThemePalette Black { get; } =
            FromRgb(0x000000, 0x101010, 0x1D1D1D, 0x080808, 0x363636, 0xF2F2F2, 0xAAAAAA, 0xDADADA, 0x303030);

        public static IReadOnlyList<(string Name, ThemePalette Palette)> Presets { get; } = Array.AsReadOnly(new[]
        {
            ("Sakura · Cherry Blossom", FromRgb(0x1B1419, 0x2A2027, 0x382933, 0x160F14, 0x644657, 0xFFF0F5, 0xCEB2BE, 0xFFC1D9, 0x573846)),
            ("Yanagi · Willow", FromRgb(0x131A17, 0x1E2922, 0x2B382E, 0x101611, 0x4F6652, 0xEFF8E9, 0xB3C8AE, 0xB9DD9D, 0x3B5140)),
            ("Fuji · Wisteria", FromRgb(0x181622, 0x252234, 0x333049, 0x12101A, 0x625781, 0xF5F0FF, 0xC3B9D8, 0xD5C0FF, 0x4F416B)),
            ("Yamabuki · Yellow Rose", FromRgb(0x1D180F, 0x2E2517, 0x40321E, 0x171109, 0x725629, 0xFFF5DE, 0xDBC39A, 0xFFD27B, 0x5A431F)),
            ("Momiji · Autumn Maple", FromRgb(0x201511, 0x31211A, 0x452B22, 0x180F0C, 0x774B3A, 0xFFF1E8, 0xD9B6A8, 0xFFA887, 0x633929)),
            ("Yuki · Snow", FromRgb(0x141A1D, 0x222C30, 0x303D43, 0x101517, 0x526C75, 0xF2FAFD, 0xBACBD0, 0xBFE7EE, 0x405A64)),
            ("Kōbai · Red Plum", FromRgb(0x20141A, 0x321D27, 0x452938, 0x190F15, 0x744A5F, 0xFFF1F6, 0xD9B4C6, 0xF29DBE, 0x593048))
        });

        static ThemePalette FromRgb(params int[] values) =>
            new ThemePalette(values.Select(rgb => Color.FromArgb(unchecked((int)0xFF000000) | rgb)));

        readonly Color[] colors;

        public ThemePalette(IEnumerable<Color> colors)
        {
            this.colors = colors.ToArray();
            if (this.colors.Length != Roles.Count) throw new ArgumentException("Incorrect theme color count.");
        }

        public Color this[ThemeColor role] => colors[(int)role];
        public bool SameColors(ThemePalette other) => colors.AsSpan().SequenceEqual(other.colors);
        public static string Hex(Color color) => $"#{color.ToArgb() & 0xFFFFFF:X6}";

        public static bool TryParseColor(string value, out Color color)
        {
            value = value?.Trim();
            if (value?.Length == 7 && value[0] == '#' &&
                int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
            {
                color = Color.FromArgb(unchecked((int)0xFF000000) | rgb);
                return true;
            }
            color = default;
            return false;
        }

        public static ThemePalette Read(string path)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 64 * 1024) throw new InvalidDataException("The theme file is larger than 64 KB.");
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out int number) || number != 1 ||
                !root.TryGetProperty("colors", out var entries) || entries.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("A GMPDT theme needs version 1 and a colors object.");
            var colors = Black.colors.ToArray();
            var seen = new HashSet<ThemeColor>();
            foreach (var entry in entries.EnumerateObject())
            {
                if (!Enum.TryParse(entry.Name, true, out ThemeColor role) ||
                    !string.Equals(entry.Name, role.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    !Enum.IsDefined(role) || !seen.Add(role))
                    throw new InvalidDataException($"Unknown or duplicate theme color: {entry.Name}");
                if (entry.Value.ValueKind != JsonValueKind.String || !TryParseColor(entry.Value.GetString(), out var color))
                    throw new InvalidDataException($"{entry.Name} must be a hex color such as #202020.");
                colors[(int)role] = color;
            }
            return new ThemePalette(colors);
        }

        public void Write(string path)
        {
            var entries = Roles.ToDictionary(role => JsonNamingPolicy.CamelCase.ConvertName(role.ToString()),
                role => Hex(this[role]));
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetRandomFileName());
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                    JsonSerializer.Serialize(stream, new { version = 1, colors = entries },
                        new JsonSerializerOptions { WriteIndented = true });
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
    }

    internal static class ThemeSettings
    {
        static string StartupPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PaintClone", "theme.json");

        public static ThemePalette LoadStartup()
        {
            try { return File.Exists(StartupPath) ? ThemePalette.Read(StartupPath) : ThemePalette.Black; }
            catch (Exception error) when (IsThemeFileError(error)) { return ThemePalette.Black; }
        }

        static bool IsThemeFileError(Exception error) =>
            error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

        public static void Show(Form owner)
        {
            var original = EditorTheme.Palette;
            var fields = new Dictionary<ThemeColor, TextBox>();
            var chips = new Dictionary<ThemeColor, Button>();
            var rows = new List<(string, Control)>();
            var presets = new ComboBox { Width = 218, DropDownStyle = ComboBoxStyle.DropDownList };
            presets.Items.Add("Choose a preset…");
            presets.Items.AddRange(ThemePalette.Presets.Select(preset => preset.Name).ToArray());
            presets.SelectedIndex = 0;
            rows.Add(("Theme preset", presets));
            foreach (var role in ThemePalette.Roles)
            {
                string label = role switch
                {
                    ThemeColor.Window => "Window and menus",
                    ThemeColor.Surface => "Panels and toolbars",
                    ThemeColor.Raised => "Headers and hover",
                    ThemeColor.Canvas => "Canvas surround",
                    ThemeColor.Muted => "Secondary text",
                    _ => role.ToString()
                };
                var field = new TextBox { Width = 134, AccessibleName = label + " hex color" };
                var chip = new Button
                {
                    Left = 144, Width = 74, Height = field.Height, Text = "Pick…",
                    AccessibleName = "Pick " + label.ToLowerInvariant() + " color", Tag = EditorTheme.ColorSwatch
                };
                var row = new Panel { Width = 250, Height = field.Height + 2 };
                row.Controls.AddRange(new Control[] { field, chip });
                rows.Add((label, row));
                fields.Add(role, field);
                chips.Add(role, chip);
            }
            var import = new Button { Text = "Import…", Width = 86 };
            var export = new Button { Text = "Export…", Left = 94, Width = 86 };
            var reset = new Button { Text = "Reset to Black", Left = 188, Width = 110 };
            var actions = new Panel { Width = 300, Height = 25 };
            actions.Controls.AddRange(new Control[] { import, export, reset });
            rows.Add(("", actions));
            using var dialog = Dlg.Create("GMPDT Theme", rows.ToArray());
            var ok = (Button)dialog.AcceptButton;
            ok.Text = "Apply";
            var status = new Label
            {
                Left = 12, Top = ok.Top, Width = ok.Left - 22, Height = 29,
                TextAlign = ContentAlignment.MiddleLeft, AccessibleName = "Theme status"
            };
            dialog.Controls.Add(status);

            ThemePalette validPalette = original;
            bool updating = false;
            void Preview()
            {
                if (updating) return;
                var colors = new List<Color>();
                foreach (var role in ThemePalette.Roles)
                {
                    if (!ThemePalette.TryParseColor(fields[role].Text, out var color))
                    {
                        status.Text = "Use a hex color such as #202020.";
                        ok.Enabled = export.Enabled = false;
                        return;
                    }
                    colors.Add(color);
                    chips[role].BackColor = color;
                    chips[role].ForeColor = EditorTheme.IsDark(color) ? Color.White : Color.Black;
                }
                validPalette = new ThemePalette(colors);
                int presetIndex = 0;
                for (int i = 0; i < ThemePalette.Presets.Count; i++)
                    if (validPalette.SameColors(ThemePalette.Presets[i].Palette)) { presetIndex = i + 1; break; }
                presets.SelectedIndex = presetIndex;
                status.Text = "";
                ok.Enabled = export.Enabled = true;
                EditorTheme.Apply(validPalette, dialog);
            }

            void Populate(ThemePalette palette)
            {
                updating = true;
                foreach (var role in ThemePalette.Roles) fields[role].Text = ThemePalette.Hex(palette[role]);
                updating = false;
                Preview();
            }

            presets.SelectionChangeCommitted += (_, _) =>
            {
                int index = presets.SelectedIndex - 1;
                if (index >= 0) Populate(ThemePalette.Presets[index].Palette);
            };

            foreach (var role in ThemePalette.Roles)
            {
                var field = fields[role];
                field.TextChanged += (_, _) => Preview();
                chips[role].Click += (_, _) =>
                {
                    using var picker = new ColorDialog { Color = validPalette[role], FullOpen = true };
                    if (picker.ShowDialog(dialog) == DialogResult.OK) field.Text = ThemePalette.Hex(picker.Color);
                };
            }

            const string themeFilter = "GMPDT theme (*.json)|*.json";
            import.Click += (_, _) =>
            {
                using var picker = new OpenFileDialog { Filter = themeFilter };
                if (picker.ShowDialog(dialog) != DialogResult.OK) return;
                try { Populate(ThemePalette.Read(picker.FileName)); }
                catch (Exception error) when (IsThemeFileError(error))
                { MessageBox.Show(dialog, error.Message, "Could not import theme", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };
            export.Click += (_, _) =>
            {
                using var picker = new SaveFileDialog { InitialDirectory = PlatformPaths.Pictures, Filter = themeFilter, FileName = "GMPDT Theme.json" };
                if (picker.ShowDialog(dialog) != DialogResult.OK) return;
                try { validPalette.Write(picker.FileName); }
                catch (Exception error) when (IsThemeFileError(error))
                { MessageBox.Show(dialog, error.Message, "Could not export theme", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };
            reset.Click += (_, _) => Populate(ThemePalette.Black);
            bool saved = false;
            dialog.FormClosing += (_, args) =>
            {
                if (dialog.DialogResult != DialogResult.OK) return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(StartupPath));
                    validPalette.Write(StartupPath);
                    saved = true;
                }
                catch (Exception error) when (IsThemeFileError(error))
                {
                    args.Cancel = true;
                    MessageBox.Show(dialog, error.Message, "Could not save theme", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            try
            {
                Populate(original);
                EditorTheme.Style(dialog);
                dialog.ShowDialog(owner);
            }
            finally
            {
                if (!saved) EditorTheme.Apply(original);
            }
        }
    }
}
