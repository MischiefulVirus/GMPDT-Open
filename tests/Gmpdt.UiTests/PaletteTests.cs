// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class PaletteTests : IDisposable
{
    private static readonly string[] DefaultGrays =
    {
        "#FFFFFF", "#E8E8E8", "#D1D1D1", "#BABABA", "#A3A3A3", "#8C8C8C",
        "#747474", "#5D5D5D", "#464646", "#2F2F2F", "#181818", "#000000",
    };

    private static readonly string[] ProfessionalPresets =
    {
        "Iron Oxide", "Quarry", "Inkwash", "Saffron Glass", "Heliotrope", "Brass Instrument",
        "Arid Dawn", "Candy Paper", "Slate and Mist", "Peach and Plum", "Garden Nocturne",
        "Phosphor Grid", "Storm Fable", "Furnace Night", "Forest Signal",
        "Solarized", "Gruvbox Dark", "Nord", "Catppuccin Mocha", "Dracula",
    };

    private readonly string root;

    public PaletteTests()
    {
        root = Path.Combine(Path.GetTempPath(), "gmpdt-palettes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session(string folder)
        {
            Window = new MainWindow { PaletteImportStore = new PaletteStore(folder) };
            Window.Show();
            Relayout();
        }

        public void Relayout()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public Button PaletteButton => Window.GetLogicalDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == "Palette");

        public Button Button(string name) => Window.GetLogicalDescendants().OfType<Button>()
            .First(button => AutomationProperties.GetName(button) == name);

        public UniformGrid Grid => Window.FindControl<UniformGrid>("PaletteGrid");

        public Button[] Swatches => Grid.Children.OfType<Button>().ToArray();

        public MenuFlyout Menu => Assert.IsType<MenuFlyout>(PaletteButton.Flyout);

        public MenuItem Preset(string name) => Menu.ItemsSource.OfType<MenuItem>()
            .SelectMany(item => item.Items.OfType<MenuItem>())
            .Concat(Menu.ItemsSource.OfType<MenuItem>())
            .Single(item => AutomationProperties.GetName(item) == name);


        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Click(Control control) =>
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void Palette_Row_Shows_The_Shared_Default_Palette_As_12x4_Swatches()
    {
        using var s = new Session(root);
        var window = s.Window;

        Assert.Equal("Default", window.PaletteName);
        Assert.Equal("default", window.PaletteId);
        Assert.Equal(1, window.PalettePageCount);
        Assert.Equal(48, window.PaletteSwatches.Count);

        var swatches = s.Swatches;
        Assert.Equal(48, swatches.Length);
        Assert.Equal(DefaultGrays, swatches.Take(12).Select(button => AutomationProperties.GetName(button)).ToArray());
        Assert.Equal("#000000", AutomationProperties.GetName(swatches[11]));
        Assert.Equal(window.PaletteSwatches[47].Hex, AutomationProperties.GetName(swatches[47]));

        Assert.NotNull(s.PaletteButton);
        Assert.NotNull(s.Button("Previous palette page"));
        Assert.False(s.Button("Next palette page").IsEnabled);
    }

    [AvaloniaFact]
    public void Chooser_Lists_Professional_And_Imported_Presets_In_Windows_Order()
    {
        using var s = new Session(root);
        var window = s.Window;
        var menu = s.Menu;

        Assert.NotNull(menu);
        var top = menu.ItemsSource.OfType<MenuItem>().ToArray();
        Assert.Equal("Default", AutomationProperties.GetName(top[0]));
        Assert.Equal("Professional palettes", (string)top[1].Header);
        Assert.Equal("Full-size palettes", (string)top[2].Header);
        Assert.Equal("Imported palettes", (string)top[3].Header);

        Assert.Equal(ProfessionalPresets,
            top[1].Items.OfType<MenuItem>().Select(item => AutomationProperties.GetName(item)).ToArray());

        var imported = top[3];
        Assert.False(imported.IsEnabled);
        var placeholder = Assert.Single(imported.Items.OfType<MenuItem>());
        Assert.Equal("No imported palettes yet", (string)placeholder.Header);
        Assert.False(placeholder.IsEnabled);

        s.Preset("Solarized").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Solarized", window.PaletteName);
        Assert.Equal("builtin:solarized", window.PaletteId);
        Assert.Equal(16, window.PaletteSwatches.Count);
        Assert.Equal("#002B36", window.PaletteSwatches[0].Hex);
        Assert.Equal(16, s.Swatches.Length);

        top[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Default", window.PaletteName);
        Assert.Equal(48, s.Swatches.Length);
    }

    [AvaloniaFact]
    public void Full_Size_Presets_Fill_One_Page_With_48_Distinct_Usable_Swatches()
    {
        using var s = new Session(root);
        var window = s.Window;
        var group = s.Menu.ItemsSource.OfType<MenuItem>().Single(item => Equals(item.Header, "Full-size palettes"));
        Assert.True(group.IsEnabled);
        Assert.Equal(new[] { "Print Room", "Portrait Studio", "Terrain Atlas", "Soft Focus", "Night Signal", "Open Color Studio" },
            group.Items.OfType<MenuItem>().Select(item => AutomationProperties.GetName(item)));

        foreach (var row in group.Items.OfType<MenuItem>())
        {
            row.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(AutomationProperties.GetName(row), window.PaletteName);
            Assert.Equal(1, window.PalettePageCount);
            Assert.Equal(0, window.PalettePage);
            Assert.Equal(12, s.Grid.Columns);
            Assert.Equal(4, s.Grid.Rows);
            Assert.Equal(48, s.Swatches.Length);
            Assert.Equal(48, window.PaletteSwatches.Select(swatch => swatch.Argb).Distinct().Count());
            Assert.All(window.PaletteSwatches, swatch => Assert.Equal(255u, swatch.Argb >> 24));
            Assert.False(s.Button("Next palette page").IsEnabled);
            Click(s.Swatches[^1]);
            Assert.Equal(window.PaletteSwatches[^1].Argb, window.PrimaryArgb);
            Assert.True(row.IsChecked);
            Assert.Single(group.Items.OfType<MenuItem>(), item => item.IsChecked);
        }

        Assert.Equal("builtin:open-color-studio", window.PaletteId);
        Assert.Equal("#212529", window.PaletteSwatches[0].Hex);
        Assert.Equal("#F8F0FC", window.PaletteSwatches[^1].Hex);
        Assert.Contains("heeyeun", ToolTip.GetTip(s.Preset("Open Color Studio")) as string);
    }

    [AvaloniaFact]
    public void Import_Uses_The_Injected_Store_And_Shows_The_Palette_In_The_Chooser()
    {
        using var s = new Session(root);
        var window = s.Window;
        string file = Path.Combine(root, "Autumn.hex");
        File.WriteAllText(file, "#112233\n#445566\n");

        Assert.True(window.TryImportPaletteFile(file, append: false, out string error), error);

        Assert.Equal("Autumn", window.PaletteName);
        Assert.StartsWith("imported:", window.PaletteId);
        Assert.Equal(2, window.PaletteSwatches.Count);
        Assert.Equal("#112233", window.PaletteSwatches[0].Hex);
        Assert.Equal("#445566", window.PaletteSwatches[1].Hex);

        // The imported palette is persisted in the injected folder, never the user's library.
        Assert.Single(Directory.GetFiles(root, "*.json"));

        var imported = s.Menu.ItemsSource.OfType<MenuItem>().Single(item => (string)item.Header == "Imported palettes");
        Assert.True(imported.IsEnabled);
        Assert.Contains(imported.Items.OfType<MenuItem>(),
            item => AutomationProperties.GetName(item) == "Autumn");
    }

    [AvaloniaFact]
    public void Failed_Import_Keeps_The_Current_Palette_And_Reports_An_Error()
    {
        using var s = new Session(root);
        var window = s.Window;
        s.Preset("Solarized").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Solarized", window.PaletteName);

        string broken = Path.Combine(root, "broken.hex");
        File.WriteAllText(broken, "not a color");
        Assert.False(window.TryImportPaletteFile(broken, append: false, out string error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Equal("Solarized", window.PaletteName);
        Assert.Equal(16, window.PaletteSwatches.Count);

        Assert.False(window.TryImportPaletteFile(Path.Combine(root, "missing.hex"), append: false, out error));
        Assert.Equal("Solarized", window.PaletteName);

        Assert.False(window.TryImportPaletteFile("relative.hex", append: false, out error));
        Assert.Equal("Solarized", window.PaletteName);
    }

    [AvaloniaFact]
    public void Appending_Swatches_Keeps_The_Name_And_Clears_The_Preset_Id()
    {
        using var s = new Session(root);
        var window = s.Window;
        string file = Path.Combine(root, "Extra.hex");
        File.WriteAllText(file, "#010203\n#040506\n");

        Assert.True(window.TryImportPaletteFile(file, append: true, out string error), error);

        Assert.Equal(50, window.PaletteSwatches.Count);
        Assert.Equal("Default", window.PaletteName);
        Assert.Null(window.PaletteId);
        Assert.Equal(2, window.PalettePageCount);
    }

    [AvaloniaFact]
    public void Long_Palettes_Paginate_12x4_And_Next_Previous_Move_Between_Pages()
    {
        using var s = new Session(root);
        var window = s.Window;
        string file = Path.Combine(root, "Long.hex");
        File.WriteAllText(file, string.Join("\n", Enumerable.Range(0, 50).Select(i => $"#{i:X2}0000")));

        Assert.True(window.TryImportPaletteFile(file, append: false, out string error), error);
        s.Relayout();

        Assert.Equal(2, window.PalettePageCount);
        Assert.Equal(48, s.Swatches.Length);
        Assert.True(s.Button("Next palette page").IsEnabled);

        Click(s.Button("Next palette page"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, window.PalettePage);
        Assert.Equal(2, s.Swatches.Length);
        Assert.False(s.Button("Next palette page").IsEnabled);

        Click(s.Button("Previous palette page"));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, window.PalettePage);
        Assert.Equal(48, s.Swatches.Length);
    }

    [AvaloniaFact]
    public void Swatches_Apply_Alpha_To_The_Primary_And_Secondary_Colors()
    {
        using var s = new Session(root);
        var window = s.Window;
        string file = Path.Combine(root, "Alpha.hex");
        // Non-.txt eight-digit hex is RRGGBBAA, so this is a half-transparent red.
        File.WriteAllText(file, "#FF000080");

        Assert.True(window.TryImportPaletteFile(file, append: false, out string error), error);
        s.Relayout();

        var swatch = Assert.Single(s.Swatches);
        var info = Assert.Single(window.PaletteSwatches);
        Assert.Equal(0x80FF0000u, info.Argb);
        Assert.Equal("#FF000080", info.Hex);
        Assert.Equal((byte)0x80, Assert.IsType<SolidColorBrush>(swatch.Background).Color.A);

        Click(swatch);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0x80FF0000u, window.PrimaryArgb);

        swatch.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var point = swatch.TranslatePoint(new Point(swatch.Bounds.Width / 2, swatch.Bounds.Height / 2), window);
        Assert.NotNull(point);
        window.MouseDown(point.Value, MouseButton.Right);
        window.MouseUp(point.Value, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0x80FF0000u, window.SecondaryArgb);
    }

    [AvaloniaFact]
    public async Task Export_Confirms_The_Actual_Palette_Name_Before_Replacing_It()
    {
        using var s = new Session(root);
        var window = s.Window;
        string stem = Path.Combine(root, "swatches");
        string path = stem + ".json";
        byte[] previous = "original user file"u8.ToArray();
        File.WriteAllBytes(path, previous);

        foreach (var (chosen, accept) in new[] { (stem, false), (path, false), (stem, true) })
        {
            var export = window.ExportPickedPaletteAsync(chosen);
            Dispatcher.UIThread.RunJobs();
            var prompt = Assert.Single(window.OwnedWindows);
            Assert.Equal("Replace existing palette?", prompt.Title);
            Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("swatches.json", StringComparison.Ordinal) == true);
            Assert.Equal(previous, File.ReadAllBytes(path));

            var response = Assert.Single(prompt.GetVisualDescendants().OfType<Button>(),
                button => Equals(button.Content, accept ? "OK" : "Cancel"));
            Click(response);
            await export;
            Assert.Empty(window.OwnedWindows);
            if (!accept) Assert.Equal(previous, File.ReadAllBytes(path));
        }

        Assert.False(File.Exists(stem));
        Assert.Equal(window.PaletteSwatches.Count, PaletteFiles.Load(path).Colors.Length);
    }

    [AvaloniaFact]
    public async Task Export_Creates_A_New_Palette_Without_A_Replace_Prompt()
    {
        using var s = new Session(root);
        string stem = Path.Combine(root, "new-swatches");
        var export = s.Window.ExportPickedPaletteAsync(stem);
        Assert.Empty(s.Window.OwnedWindows);
        await export;
        Assert.Equal(s.Window.PaletteSwatches.Count, PaletteFiles.Load(stem + ".json").Colors.Length);
        Assert.False(File.Exists(stem));
    }

    [AvaloniaFact]
    public void Export_Writes_The_Active_Palette_With_The_Shared_Encoder()
    {
        using var s = new Session(root);
        var window = s.Window;
        string file = Path.Combine(root, "out.hex");

        Assert.True(window.TryExportPalette(file, out string error), error);
        Assert.True(File.Exists(file));

        var lines = File.ReadAllLines(file).Where(line => line.Length > 0).ToArray();
        Assert.Equal(window.PaletteSwatches.Count, lines.Length);
        Assert.Equal(window.PaletteSwatches[0].Hex, lines[0]);
        Assert.Equal(window.PaletteSwatches[^1].Hex, lines[^1]);
    }
}
