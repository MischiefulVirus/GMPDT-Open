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

        // Each full-size preset is four rows: two six-color ramps per row.
        internal const int PageColumns = 12;
        internal const int PageRows = 4;
        internal const int PageSize = PageColumns * PageRows;

        internal static readonly PalettePreset[] FullSize =
        {
            Original("print-room", "Print Room", "Inky neutrals, dry paper, and muted spot-color ramps for print-like artwork.",
                "#171717", "#30302E", "#4B4B47", "#6D6D65", "#9F9E91", "#D0CEC2",
                "#30231D", "#5A4535", "#7D6550", "#A48B6E", "#CDB996", "#F4E7C8",
                "#3D171D", "#681F25", "#90302C", "#BF423A", "#DC6860", "#F2B3A1",
                "#432516", "#6C381C", "#9B521F", "#C9772A", "#E5A645", "#F8D992",
                "#231B35", "#3D2A54", "#5A3F73", "#80649A", "#AB90BB", "#D6C6DE",
                "#182D43", "#214B6B", "#2F6E97", "#4E92B7", "#88B9CE", "#BDDCE4",
                "#172E2D", "#244946", "#366C67", "#4E8D81", "#81ADA0", "#BFD3BE",
                "#282A18", "#454829", "#636738", "#848753", "#AAB17B", "#D3D8AC"),

            Original("portrait-studio", "Portrait Studio", "Warm, rose, golden, and olive skin-tone ramps with cool shadows and fabric accents.",
                "#281511", "#49291D", "#6B4130", "#966148", "#C58E68", "#EDBF91",
                "#2D1820", "#512B37", "#754049", "#9C5B63", "#CA8589", "#F0B9B5",
                "#302016", "#5E3C23", "#895B31", "#B37E4A", "#D9A465", "#F4CD92",
                "#231D18", "#463C27", "#6A5940", "#92805C", "#B9A580", "#E4D2A5",
                "#2B1616", "#4D2320", "#793A30", "#A65342", "#CD7964", "#EFA491",
                "#3B201B", "#694137", "#986659", "#C7917B", "#E8B69D", "#F9DDC4",
                "#191827", "#31283C", "#4F415C", "#706580", "#998EA7", "#C4B9CC",
                "#142228", "#27414B", "#3B636D", "#5E8890", "#86ADB1", "#BBD4D1"),

            Original("terrain-atlas", "Terrain Atlas", "Practical shadow-to-light ramps for sky, water, stone, soil, grass, and foliage.",
                "#162224", "#24404A", "#385D70", "#547C90", "#83A7B7", "#C2DBE2",
                "#162928", "#254741", "#306558", "#47856C", "#6DA68A", "#B2CEC0",
                "#18231B", "#283B28", "#415337", "#5D7147", "#869760", "#B8C897",
                "#292B1B", "#474A26", "#686A36", "#878849", "#ABAD69", "#D8D99D",
                "#2B1E1A", "#4F3227", "#704937", "#97644C", "#C48C69", "#E8BA96",
                "#31281E", "#544530", "#786445", "#A18A62", "#C7AF80", "#EDDDC0",
                "#24272C", "#424850", "#626D74", "#82928F", "#ADBBB1", "#D5DFD3",
                "#3E2426", "#6B3840", "#9C5454", "#C77867", "#E6A47F", "#F8D5A8"),

            Original("soft-focus", "Soft Focus", "Powdery tints with enough shadow tones to model form rather than just fill pastels.",
                "#46304C", "#664969", "#8A6488", "#B58FAD", "#D7B7CF", "#EFE1EA",
                "#4A313E", "#744B5C", "#9A697B", "#BE8F9B", "#E0B5BC", "#F4DFE0",
                "#4C332C", "#755146", "#A27462", "#C89A85", "#E7C2AC", "#F9EBDA",
                "#49402E", "#6C6045", "#978363", "#B9A480", "#D9CAA5", "#F3EADB",
                "#32413D", "#4E6157", "#6D8376", "#8FA697", "#B7C8B7", "#E1E9DD",
                "#30424B", "#486574", "#688C98", "#8EB0B7", "#B5CBD0", "#DFEBEE",
                "#3C3852", "#595674", "#7C7898", "#9D9ABC", "#BDC0D9", "#E6E7F2",
                "#37363D", "#55535A", "#777579", "#9B9999", "#C0BEBC", "#E8E6E3"),

            Original("night-signal", "Night Signal", "Deep screen blacks and electric synth accents for masks, glitch art, and cover design.",
                "#0C101A", "#172030", "#243449", "#39516A", "#6A8298", "#C0D2DF",
                "#100B32", "#211252", "#382483", "#5842B9", "#856CF1", "#C4B4FF",
                "#001B28", "#003A52", "#005A84", "#008DB2", "#2CDDFA", "#B5F9FF",
                "#08201B", "#074432", "#086C53", "#15A974", "#54F4A0", "#C8FFE0",
                "#172001", "#354000", "#5F7303", "#97AA00", "#CFE911", "#F5FFB2",
                "#281407", "#52250A", "#8B3C08", "#CB5709", "#FF8929", "#FFC88A",
                "#280A13", "#520D23", "#89103B", "#CB1253", "#FF4069", "#FFAFBF",
                "#260A29", "#4F1050", "#81177C", "#B824B0", "#FF50DE", "#FFBFF0"),

            new PalettePreset("builtin:open-color-studio", "Open Color Studio", FromHex(
                "#212529", "#495057", "#ADB5BD", "#DEE2E6", "#F1F3F5", "#F8F9FA",
                "#C92A2A", "#F03E3E", "#FF6B6B", "#FFA8A8", "#FFE3E3", "#FFF5F5",
                "#D9480F", "#F76707", "#FF922B", "#FFC078", "#FFE8CC", "#FFF4E6",
                "#E67700", "#F59F00", "#FCC419", "#FFE066", "#FFF3BF", "#FFF9DB",
                "#087F5B", "#0CA678", "#20C997", "#63E6BE", "#C3FAE8", "#E6FCF5",
                "#1864AB", "#1C7ED6", "#339AF0", "#74C0FC", "#D0EBFF", "#E7F5FF",
                "#364FC7", "#4263EB", "#5C7CFA", "#91A7FF", "#DBE4FF", "#EDF2FF",
                "#862E9C", "#AE3EC9", "#CC5DE8", "#E599F7", "#F3D9FA", "#F8F0FC"),
                "heeyeun / Open Color", "https://github.com/yeun/open-color/blob/3a716ee1f5ff5456db33cb8a6e964afdca1e7bc3/open-color.json",
                "Forty-eight colors from eight Open Color ramps, ordered dark to light. MIT-licensed.")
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
            const int columns = PageColumns;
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
