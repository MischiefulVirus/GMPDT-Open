using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace PaintClone
{
    internal sealed record PalettePreset(string Id, string Name, Swatch[] Colors, string Credit, string Source, string Description = "");

    internal static class PaletteLibrary
    {
        internal static readonly PalettePreset[] BuiltIns =
        {
            Original("iron-oxide", "Iron Oxide", "Dark earths, rusty reds, and soft highlights.",
                "#211A19", "#45302D", "#703B32", "#A64B38", "#D4825D", "#F4CAB0"),
            Original("quarry", "Quarry", "Cool gray stone with mineral accents.",
                "#172428", "#304148", "#506269", "#768888", "#A4AC9A", "#D6C7A7"),
            Original("inkwash", "Inkwash", "Blue-gray ink fading into pale paper.",
                "#111723", "#24304A", "#425271", "#6F80A0", "#AFBACE", "#E9E5DF"),
            Original("saffron-glass", "Saffron Glass", "Honeyed gold against blue-green glass.",
                "#20252F", "#285C62", "#67A6A3", "#794126", "#B96B22", "#EBB657", "#F7DF9F"),
            Original("heliotrope", "Heliotrope", "Layered plum, lilac, and cream.",
                "#221A2A", "#4A315B", "#765283", "#A57BA8", "#D9AED0", "#F4E8D0"),
            Original("brass-instrument", "Brass Instrument", "Warm metal and subdued blue shadows.",
                "#20282E", "#41464B", "#694C2D", "#9C6E39", "#C79D58", "#F2DCA7"),
            Original("arid-dawn", "Arid Dawn", "Dry landscape colors with a cool morning sky.",
                "#3B2D34", "#795354", "#B7795C", "#D9AA78", "#ECD1A3", "#729DAB", "#BAD3D5"),
            Original("candy-paper", "Candy Paper", "Bright paper-cutout colors with a deep shadow.",
                "#351D47", "#EC7795", "#F7BC5C", "#F7E4AD", "#5DBCB4", "#607EC1"),
            Original("slate-and-mist", "Slate and Mist", "Obscured horizon colors in mineral blues.",
                "#1B2933", "#344954", "#596B77", "#889DA3", "#B7C7C7", "#DFE7E1"),
            Original("peach-plum", "Peach and Plum", "Warm portrait midtones and purple shadows.",
                "#302135", "#553349", "#845261", "#BF7D79", "#E7A992", "#F7D8BC"),
            Original("garden-nocturne", "Garden Nocturne", "Muted foliage with amber lamplight.",
                "#20271F", "#353B28", "#53633B", "#7D8D54", "#B0A961", "#D2B87B", "#E7D8A7"),
            Original("phosphor-grid", "Phosphor Grid", "Cool blacks and bright terminal greens.",
                "#0E201E", "#204138", "#22594E", "#28846A", "#4BC58B", "#A2E89C"),
            Original("storm-fable", "Storm Fable", "Painted clouds, pale sky, and forest shadows.",
                "#263237", "#38505B", "#617E87", "#92A9AC", "#B5C9C5", "#D8DCC3", "#646D40"),
            Original("furnace-night", "Furnace Night", "Hot orange against navy and cool steel.",
                "#171F30", "#293C55", "#43657C", "#78949C", "#8C3C35", "#D96136", "#FF9D52"),
            Original("forest-signal", "Forest Signal", "Deep woodland greens with warm red and lemon accents.",
                "#171C24", "#293839", "#435F48", "#718853", "#A2A961", "#E9BF62", "#C35355"),

            new PalettePreset("builtin:solarized", "Solarized", FromHex(
                "#002B36", "#073642", "#586E75", "#657B83", "#839496", "#93A1A1", "#EEE8D5", "#FDF6E3",
                "#B58900", "#CB4B16", "#DC322F", "#D33682", "#6C71C4", "#268BD2", "#2AA198", "#859900"),
                "Ethan Schoonover", "https://github.com/altercation/solarized/tree/62f656a02f93c5190a8753159e34b385588d5ff3",
                "Sixteen-color scientific low-contrast system designed for terminal and UI work."),

            new PalettePreset("builtin:gruvbox-dark", "Gruvbox Dark", FromHex(
                "#282828", "#3C3836", "#504945", "#665C54", "#7C6F64", "#FBF1C7", "#EBDBB2", "#D5C4A1",
                "#BDAE93", "#A89984", "#CC241D", "#98971A", "#D79921", "#458588", "#B16286", "#689D6A", "#FE8019"),
                "Morhetz / Gruvbox Community", "https://github.com/gruvbox-community/gruvbox/blob/180ad85971343df68be3422a5630fa84e45a9ab2/colors/gruvbox.vim",
                "Warm retro groove palette with earthy backgrounds and high-legibility accents."),

            new PalettePreset("builtin:nord", "Nord", FromHex(
                "#2E3440", "#3B4252", "#434C5E", "#4C566A", "#D8DEE9", "#E5E9F0", "#ECEFF4",
                "#8FBCBB", "#88C0D0", "#81A1C1", "#5E81AC", "#BF616A", "#D08770", "#EBCB8B", "#A3BE8C", "#B48EAD"),
                "Nord Theme", "https://github.com/nordtheme/nord/tree/1cef71605416a222e57225b544540ce0fcec18d4",
                "Arctic-inspired professional theme system with cool neutrals and muted accents."),

            new PalettePreset("builtin:catppuccin-mocha", "Catppuccin Mocha", FromHex(
                "#F5E0DC", "#F2CDCD", "#F5C2E7", "#CBA6F7", "#F38BA8", "#EBA0AC", "#FAB387", "#F9E2AF",
                "#A6E3A1", "#94E2D5", "#89DCEB", "#74C7EC", "#89B4FA", "#B4BEFE", "#CDD6F4", "#BAC2DE",
                "#A6ADC8", "#9399B2", "#7F849C", "#6C7086", "#585B70", "#45475A", "#313244", "#1E1E2E", "#181825", "#11111B"),
                "Catppuccin", "https://github.com/catppuccin/palette/tree/07d02aa110ef9eb7e7427afca5c73ba9cf7f8ebd",
                "Soothing pastel accent system over layered mocha surfaces."),

            new PalettePreset("builtin:dracula", "Dracula", FromHex(
                "#282A36", "#44475A", "#F8F8F2", "#6272A4", "#8BE9FD", "#50FA7B", "#FFB86C", "#FF79C6", "#BD93F9", "#FF5555", "#F1FA8C"),
                "Dracula Theme", "https://github.com/dracula/dracula-theme/tree/f7dd2bb6a8a35637a398e8a8a3a0bab5174aa18d",
                "High-contrast dark theme with vivid cyan, green, pink, purple, and yellow accents.")
        };

        private static PalettePreset Original(string id, string name, string description, params string[] colors) =>
            new PalettePreset("builtin:" + id, name, FromHex(colors), "GMPDT", "", description);

        internal static PalettePreset DefaultPalette { get; } = new PalettePreset(
            "default", "Default", MakeDefaultColors().Select(c => new Swatch(c)).ToArray(), "GMPDT", "", "The original grayscale and HSL color-wheel palette.");

        internal static string ImportedDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PaintClone", "Palettes");

        internal static List<PalettePreset> LoadImported()
        {
            var palettes = new List<PalettePreset>();
            if (!Directory.Exists(ImportedDirectory)) return palettes;
            foreach (string path in Directory.EnumerateFiles(ImportedDirectory, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var loaded = PaletteFiles.Load(path);
                    palettes.Add(new PalettePreset(
                        "imported:" + Path.GetFileNameWithoutExtension(path), loaded.Name, loaded.Colors,
                        "Imported palette", path, "Saved in the local GMPDT palette library."));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)
                {
                    System.Diagnostics.Trace.WriteLine(ex);
                }
            }
            return palettes.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal static PalettePreset RememberImported(string name, Swatch[] colors)
        {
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

            Directory.CreateDirectory(ImportedDirectory);
            string file = Guid.NewGuid().ToString("N") + ".json";
            string path = Path.Combine(ImportedDirectory, file);
            PaletteFiles.Save(path, uniqueName, colors, true);
            return new PalettePreset(
                "imported:" + Path.GetFileNameWithoutExtension(file), uniqueName, colors,
                "Imported palette", path, "Saved in the local GMPDT palette library.");
        }

        private static Color[] MakeDefaultColors()
        {
            const int columns = 12;
            var colors = new List<Color>();
            for (int i = 0; i < columns; i++)
            {
                int gray = 255 - i * 255 / (columns - 1);
                colors.Add(Color.FromArgb(gray, gray, gray));
            }
            foreach (double lightness in new[] { 0.73, 0.5, 0.27 })
                for (int i = 0; i < columns; i++)
                    colors.Add(Color.FromArgb(Fx.FromHsl(i * 30, 0.94, lightness)));
            return colors.ToArray();
        }

        internal static Swatch[] FromHex(params string[] hex)
        {
            return hex.Select(value =>
            {
                string normalized = value.StartsWith('#') ? value : "#" + value;
                return new Swatch(ColorTranslator.FromHtml(normalized));
            }).ToArray();
        }
    }
}
