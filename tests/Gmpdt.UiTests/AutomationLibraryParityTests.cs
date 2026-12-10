// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationLibraryParityTests
{
    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Root = Path.Combine(Path.GetTempPath(), "gmpdt-libraries-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string Palettes => Path.Combine(Root, "palettes");

        public string Brushes => Path.Combine(Root, "brushes");

        public string At(string name) => Path.Combine(Root, name);

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class Session : IDisposable
    {
        public Session(string paletteFolder, string brushFolder)
        {
            Window = new MainWindow
            {
                PaletteImportStore = new PaletteStore(paletteFolder),
                CustomBrushStore = new CustomBrushLibrary(brushFolder),
            };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public MainWindow Window { get; }

        public Document Document => Window.FindControl<DocumentView>("View")!.Document;

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value ?? new { });

    private static JsonElement Library(MainWindow window, string command, object args = null)
    {
        Assert.True(window.TryExecuteAutomationLibraries(command, Args(args), out object result), command);
        return JsonSerializer.SerializeToElement(result);
    }

    private static JsonElement Automation(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, Args(args)));

    [AvaloniaFact]
    public void Get_List_And_Select_Palette_Match_The_WinForms_Shape()
    {
        using var temp = new TempFolder();
        using var session = new Session(temp.Palettes, temp.Brushes);
        var window = session.Window;

        var current = Library(window, "get_palette");
        Assert.Equal("Default", current.GetProperty("name").GetString());
        var swatches = current.GetProperty("colors");
        Assert.Equal(window.PaletteSwatches.Count, swatches.GetArrayLength());
        var first = swatches[0];
        Assert.Equal(0, first.GetProperty("index").GetInt32());
        Assert.Equal("#FFFFFF", first.GetProperty("hex").GetString());
        Assert.Equal("#FFFFFFFF", first.GetProperty("argb").GetString());

        var palettes = Library(window, "list_palettes");
        Assert.Equal("default", palettes.GetProperty("activeId").GetString());
        Assert.Equal("Default", palettes.GetProperty("activeName").GetString());
        var defaultPalette = palettes.GetProperty("defaultPalette");
        Assert.Equal("default", defaultPalette.GetProperty("id").GetString());
        Assert.Equal(48, defaultPalette.GetProperty("count").GetInt32());
        Assert.True(palettes.GetProperty("professional").GetArrayLength() > 0);
        Assert.Equal(0, palettes.GetProperty("imported").GetArrayLength());

        var selected = Library(window, "select_palette", new { id = "builtin:solarized" });
        Assert.Equal("builtin:solarized", selected.GetProperty("id").GetString());
        Assert.Equal("Solarized", selected.GetProperty("name").GetString());
        Assert.Equal(16, selected.GetProperty("count").GetInt32());
        Assert.Equal("builtin:solarized", window.PaletteId);
        Assert.Equal("Solarized", window.PaletteName);
        Assert.Equal("#002B36", window.PaletteSwatches[0].Hex);

        var fullSize = palettes.GetProperty("fullSize").EnumerateArray().ToArray();
        Assert.Equal(6, fullSize.Length);
        Assert.All(fullSize, preset => Assert.Equal(48, preset.GetProperty("count").GetInt32()));
        var openColor = Assert.Single(fullSize, preset => preset.GetProperty("id").GetString() == "builtin:open-color-studio");
        Assert.Contains("heeyeun", openColor.GetProperty("credit").GetString());
        var full = Library(window, "select_palette", new { id = "builtin:open-color-studio" });
        Assert.Equal(48, full.GetProperty("count").GetInt32());
        Assert.Equal("Open Color Studio", window.PaletteName);
        Assert.Equal(1, window.PalettePageCount);

        Assert.Throws<ArgumentException>(() =>
        {
            window.TryExecuteAutomationLibraries("select_palette", Args(new { id = "missing" }), out _);
        });
    }

    [AvaloniaFact]
    public void Load_Palette_Uses_The_Injected_Store_And_Use_Swatch_Keeps_Alpha()
    {
        using var temp = new TempFolder();
        using var session = new Session(temp.Palettes, temp.Brushes);
        var window = session.Window;
        string file = temp.At("Alpha.hex");
        File.WriteAllText(file, "#FF000080\n#112233\n");

        var loaded = Library(window, "load_palette", new { path = file, append = false });
        Assert.Equal("Alpha", loaded.GetProperty("name").GetString());
        Assert.Equal(2, loaded.GetProperty("count").GetInt32());
        Assert.Equal("Alpha", window.PaletteName);
        Assert.StartsWith("imported:", window.PaletteId);
        // The import is persisted only in the injected scratch folder.
        Assert.Single(Directory.GetFiles(temp.Palettes, "*.json"));

        var primary = Library(window, "use_swatch", new { index = 0 });
        Assert.True(primary.GetProperty("ok").GetBoolean());
        Assert.Equal(0x80FF0000u, window.PrimaryArgb);

        var secondary = Library(window, "use_swatch", new { index = 1, secondary = true });
        Assert.True(secondary.GetProperty("ok").GetBoolean());
        Assert.Equal(0xFF112233u, window.SecondaryArgb);
    }

    [AvaloniaFact]
    public void Save_Palette_Writes_The_Active_Palette_And_Requires_Overwrite()
    {
        using var temp = new TempFolder();
        using var session = new Session(temp.Palettes, temp.Brushes);
        var window = session.Window;
        Library(window, "select_palette", new { id = "builtin:solarized" });
        string file = temp.At("out.hex");

        var saved = Library(window, "save_palette", new { path = file });
        Assert.Equal(file, saved.GetProperty("path").GetString());
        Assert.True(File.Exists(file));
        var lines = File.ReadAllLines(file).Where(line => line.Length > 0).ToArray();
        Assert.Equal(window.PaletteSwatches.Count, lines.Length);
        Assert.Equal(window.PaletteSwatches[0].Hex, lines[0]);

        // An existing destination is refused unless overwrite is requested.
        Assert.ThrowsAny<IOException>(() =>
        {
            window.TryExecuteAutomationLibraries("save_palette", Args(new { path = file }), out _);
        });

        Library(window, "save_palette", new { path = file, overwrite = true });
        Assert.True(File.Exists(file));
    }

    [AvaloniaFact]
    public void Brush_Commands_List_Select_Load_And_Reject_Unknown_Input()
    {
        using var temp = new TempFolder();
        using var session = new Session(temp.Palettes, temp.Brushes);
        var window = session.Window;

        var brushes = Library(window, "list_brushes");
        Assert.True(brushes.GetArrayLength() >= BrushPreset.Builtins.Length);
        var round = brushes.EnumerateArray().Single(entry => entry.GetProperty("Name").GetString() == "Round");
        Assert.False(round.GetProperty("custom").GetBoolean());
        Assert.True(round.TryGetProperty("DefaultHardness", out _));
        Assert.True(round.TryGetProperty("Stabilization", out _));

        var chosen = Library(window, "select_brush", new { name = "Watercolor" });
        Assert.Equal("Watercolor", chosen.GetProperty("name").GetString());
        Assert.Equal("Watercolor", window.CurrentBrush.Name);

        var injected = new BrushPreset("Injected Brush", DefaultSize: 9, DefaultHardness: 80);
        string brushPath = temp.At("injected.json");
        injected.Save(brushPath);
        var loaded = Library(window, "load_brush", new { path = brushPath });
        Assert.Equal("Injected Brush", loaded.GetProperty("name").GetString());
        Assert.False(loaded.GetProperty("hasTip").GetBoolean());
        Assert.Equal("Injected Brush", window.CurrentBrush.Name);
        Assert.Contains(window.CustomBrushPresets, preset => preset.Name == "Injected Brush");

        var refreshed = Library(window, "list_brushes");
        Assert.Contains(refreshed.EnumerateArray(), entry =>
            entry.GetProperty("Name").GetString() == "Injected Brush" && entry.GetProperty("custom").GetBoolean());

        Assert.Throws<ArgumentException>(() =>
        {
            window.TryExecuteAutomationLibraries("select_brush", Args(new { name = "No Such Brush" }), out _);
        });

        string broken = temp.At("broken.json");
        File.WriteAllText(broken, "{ this is not a brush preset");
        Assert.Throws<ArgumentException>(() =>
        {
            window.TryExecuteAutomationLibraries("load_brush", Args(new { path = broken }), out _);
        });
        Assert.Equal("Injected Brush", window.CurrentBrush.Name);
    }

    [AvaloniaFact]
    public void Use_Swatch_Drives_Committed_Pixels_And_Undo_Restores_Them()
    {
        using var temp = new TempFolder();
        using var session = new Session(temp.Palettes, temp.Brushes);
        var window = session.Window;
        string file = temp.At("Solid.hex");
        File.WriteAllText(file, "#112233\n");
        Library(window, "load_palette", new { path = file });
        Library(window, "use_swatch", new { index = 0 });
        Assert.Equal(0xFF112233u, window.PrimaryArgb);

        var document = session.Document;
        int history = document.HI;
        Automation(window, "paint_stroke", new
        {
            points = new[] { new { x = 100, y = 100 } },
            size = 40,
            color = "#" + window.PrimaryArgb.ToString("X8"),
        });
        Assert.True(document.HI > history);
        var painted = Automation(window, "sample_pixel", new { x = 100, y = 100, merged = true });
        Assert.Equal("#FF112233", painted.GetProperty("color").GetString());

        Automation(window, "history", new { action = "undo" });
        var restored = Automation(window, "sample_pixel", new { x = 100, y = 100, merged = true });
        Assert.Equal("#FFFFFFFF", restored.GetProperty("color").GetString());
    }
}
