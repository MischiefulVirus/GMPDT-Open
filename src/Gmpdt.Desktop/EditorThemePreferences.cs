// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Media;

namespace PaintClone
{
    internal enum EditorThemeRole { Window, Surface, Raised, Canvas, Border, Text, Muted, Accent, Selection }

    /// <summary>The original WinForms palette, using the same nine roles and version-1 JSON interchange.</summary>
    internal sealed class EditorThemePalette
    {
        internal static IReadOnlyList<EditorThemeRole> Roles { get; } = Array.AsReadOnly(Enum.GetValues<EditorThemeRole>());
        internal static EditorThemePalette Black { get; } =
            Rgb(0x000000, 0x101010, 0x1D1D1D, 0x080808, 0x363636, 0xF2F2F2, 0xAAAAAA, 0xDADADA, 0x303030);

        internal static IReadOnlyList<(string Name, EditorThemePalette Palette)> Presets { get; } = Array.AsReadOnly(new[]
        {
            ("Sakura · Cherry Blossom", Rgb(0x1B1419, 0x2A2027, 0x382933, 0x160F14, 0x644657, 0xFFF0F5, 0xCEB2BE, 0xFFC1D9, 0x573846)),
            ("Yanagi · Willow", Rgb(0x131A17, 0x1E2922, 0x2B382E, 0x101611, 0x4F6652, 0xEFF8E9, 0xB3C8AE, 0xB9DD9D, 0x3B5140)),
            ("Fuji · Wisteria", Rgb(0x181622, 0x252234, 0x333049, 0x12101A, 0x625781, 0xF5F0FF, 0xC3B9D8, 0xD5C0FF, 0x4F416B)),
            ("Yamabuki · Yellow Rose", Rgb(0x1D180F, 0x2E2517, 0x40321E, 0x171109, 0x725629, 0xFFF5DE, 0xDBC39A, 0xFFD27B, 0x5A431F)),
            ("Momiji · Autumn Maple", Rgb(0x201511, 0x31211A, 0x452B22, 0x180F0C, 0x774B3A, 0xFFF1E8, 0xD9B6A8, 0xFFA887, 0x633929)),
            ("Yuki · Snow", Rgb(0x141A1D, 0x222C30, 0x303D43, 0x101517, 0x526C75, 0xF2FAFD, 0xBACBD0, 0xBFE7EE, 0x405A64)),
            ("Kōbai · Red Plum", Rgb(0x20141A, 0x321D27, 0x452938, 0x190F15, 0x744A5F, 0xFFF1F6, 0xD9B4C6, 0xF29DBE, 0x593048)),
            // Palette adaptations with pinned sources and MIT notices in docs/THEME-NOTICES.md.
            ("Nord", Rgb(0x2E3440, 0x3B4252, 0x434C5E, 0x252A34, 0x5E81AC, 0xECEFF4, 0xD8DEE9, 0x88C0D0, 0x4C566A)),
            ("Dracula", Rgb(0x282A36, 0x313442, 0x3B3D4E, 0x242530, 0x6272A4, 0xF8F8F2, 0xBCC2D3, 0xBD93F9, 0x44475A)),
            ("Solarized Dark", Rgb(0x002B36, 0x073642, 0x103D49, 0x00232C, 0x586E75, 0xEEE8D5, 0xADB9B6, 0x2AA198, 0x0E4A65)),
            ("Ayu Mirage", Rgb(0x1F2430, 0x242936, 0x282E3B, 0x181C26, 0x6E7C8F, 0xFEFAEC, 0xAAB7CD, 0xFFCC66, 0x2B4768)),
            ("Tokyo Night Storm", Rgb(0x1F2335, 0x24283B, 0x292E42, 0x1B1E2E, 0x3B4261, 0xC0CAF5, 0xA9B1D6, 0x7AA2F7, 0x2C324A)),
            ("Rosé Pine Moon", Rgb(0x232136, 0x2A273F, 0x393552, 0x1F1D30, 0x56526E, 0xE0DEF4, 0xB8B5CF, 0xC4A7E7, 0x44415A)),
            ("One Dark Pro", Rgb(0x21252B, 0x282C34, 0x2C313C, 0x21252B, 0x3E4452, 0xABB2BF, 0x9DA5B4, 0x98C379, 0x2C313A)),
            ("Catppuccin Frappé", Rgb(0x292C3C, 0x303446, 0x414559, 0x232634, 0x626880, 0xC6D0F5, 0xB5BFE2, 0xCA9EE6, 0x51576D)),
            ("Catppuccin Macchiato", Rgb(0x1E2030, 0x24273A, 0x363A4F, 0x181926, 0x5B6078, 0xCAD3F5, 0xB8C0E0, 0xC6A0F6, 0x494D64)),
            ("Catppuccin Mocha", Rgb(0x181825, 0x1E1E2E, 0x313244, 0x11111B, 0x585B70, 0xCDD6F4, 0xBAC2DE, 0xCBA6F7, 0x45475A)),
        });

        private static EditorThemePalette Rgb(params uint[] values) =>
            new(values.Select(rgb => Color.FromUInt32(0xFF000000u | rgb)));

        private readonly Color[] colors;

        internal EditorThemePalette(IEnumerable<Color> values)
        {
            colors = values.Select(c => Color.FromRgb(c.R, c.G, c.B)).ToArray();
            if (colors.Length != Roles.Count) throw new ArgumentException("Incorrect theme color count.");
        }

        internal Color this[EditorThemeRole role] => colors[(int)role];
        internal bool SameColors(EditorThemePalette other) => colors.AsSpan().SequenceEqual(other.colors);
        internal static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

        internal static bool TryParseColor(string value, out Color color)
        {
            value = value?.Trim();
            if (value?.Length == 7 && value[0] == '#' &&
                uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
            {
                color = Color.FromUInt32(0xFF000000u | rgb);
                return true;
            }
            color = default;
            return false;
        }

        internal static EditorThemePalette Read(string path)
        {
            using var stream = File.OpenRead(path);
            // Bound the actual read as well as the opening file length.
            const int limit = 64 * 1024;
            var bytes = new byte[limit + 1];
            int length = stream.ReadAtLeast(bytes, bytes.Length, false);
            if (length > limit) throw new InvalidDataException("The theme file is larger than 64 KB.");
            using var document = JsonDocument.Parse(bytes.AsMemory(0, length));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out int number) || number != 1 ||
                !root.TryGetProperty("colors", out var entries) || entries.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("A GMPDT theme needs version 1 and a colors object.");

            var colors = Black.colors.ToArray();
            var seen = new HashSet<EditorThemeRole>();
            foreach (var entry in entries.EnumerateObject())
            {
                if (!Enum.TryParse(entry.Name, true, out EditorThemeRole role) ||
                    !string.Equals(entry.Name, role.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    !Enum.IsDefined(role) || !seen.Add(role))
                    throw new InvalidDataException($"Unknown or duplicate theme color: {entry.Name}");
                if (entry.Value.ValueKind != JsonValueKind.String || !TryParseColor(entry.Value.GetString(), out var color))
                    throw new InvalidDataException($"{entry.Name} must be a hex color such as #202020.");
                colors[(int)role] = color;
            }
            return new EditorThemePalette(colors);
        }

        internal void Write(string path)
        {
            string fullPath = Path.GetFullPath(path);
            var entries = Roles.ToDictionary(role => JsonNamingPolicy.CamelCase.ConvertName(role.ToString()),
                role => Hex(this[role]));
            string staging = Path.Combine(Path.GetDirectoryName(fullPath)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write))
                    JsonSerializer.Serialize(stream, new { version = 1, colors = entries },
                        new JsonSerializerOptions { WriteIndented = true });
                File.Move(staging, fullPath, overwrite: true);
            }
            finally
            {
                try { File.Delete(staging); }
                catch (Exception error) when (EditorThemePreferences.IsFileError(error)) { }
            }
        }
    }

    internal static class EditorThemePreferences
    {
        internal static string StartupPath
        {
            get
            {
                string directory = StudioProfileStore.ResolveDirectory();
                return directory == null ? null : Path.Combine(directory, "theme.json");
            }
        }

        private static string LegacyStartupPath()
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(root) ? null : Path.Combine(root, "PaintClone", "theme.json");
        }

        internal static EditorThemePalette LoadStartup() => Load(StartupPath, LegacyStartupPath());

        internal static EditorThemePalette Load(string path, string legacyPath = null)
        {
            try
            {
                if (File.Exists(path)) return EditorThemePalette.Read(path);
                if (File.Exists(legacyPath)) return EditorThemePalette.Read(legacyPath);
            }
            catch (Exception error) when (IsFileError(error)) { }
            return EditorThemePalette.Black;
        }

        internal static bool IsFileError(Exception error) =>
            error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                or ArgumentException or NotSupportedException;
    }
}
