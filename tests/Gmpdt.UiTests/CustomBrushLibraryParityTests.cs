// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CustomBrushLibraryParityTests
{
    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gmpdt-brush-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string At(string name) => System.IO.Path.Combine(Root, name);

        public string Brushes => System.IO.Path.Combine(Root, "library");

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class Session : IDisposable
    {
        public Session()
        {
            Window = new MainWindow();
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

    private static void Click(Window dialog, string label)
    {
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Importing_A_Local_Preset_Selects_It_Persists_It_And_Leaves_History_Alone()
    {
        using var temp = new TempFolder();
        using var session = new Session();
        var window = session.Window;
        window.CustomBrushStore = new CustomBrushLibrary(temp.Brushes);
        var document = session.Document;
        int history = document.HI;
        bool dirty = document.Dirty;

        var source = new BrushPreset("Imported Ink", Grain: .2f, Scatter: .1f, Rotation: 15,
            RotationJitter: 30, FollowStroke: true, TextureScale: 1.5f, WetMix: .2f, Taper: .4f,
            Stabilization: .5f, DefaultHardness: 90, DefaultSize: 12, DefaultSpacing: 8, Opacity: .8f);
        string path = temp.At("imported-ink.json");
        source.Save(path);

        Assert.True(window.TryImportBrushFile(path, out string error), error);
        Assert.Null(error);

        Assert.True(CustomBrushLibrary.BrushesEquivalent(source, window.CurrentBrush));
        Assert.Contains(window.CustomBrushPresets, preset => preset.Name == "Imported Ink");

        // The import is written into the per-user library, not the picked source location.
        var reloaded = new CustomBrushLibrary(temp.Brushes).Load();
        Assert.Contains(reloaded, preset => CustomBrushLibrary.BrushesEquivalent(preset, source));
        Assert.True(File.Exists(path));

        Assert.Equal(history, document.HI);
        Assert.Equal(dirty, document.Dirty);
    }

    [AvaloniaFact]
    public void Importing_A_Local_Tip_Image_Builds_A_Tip_Brush_And_Selects_It()
    {
        using var temp = new TempFolder();
        using var session = new Session();
        var window = session.Window;
        window.CustomBrushStore = new CustomBrushLibrary(temp.Brushes);
        var document = session.Document;
        int history = document.HI;

        string path = temp.At("tip.png");
        using (var bitmap = Px.Make(16, 10))
        {
            bitmap.SetPixel(4, 4, SD.Color.FromArgb(255, 16, 32, 64));
            bitmap.SetPixel(5, 4, SD.Color.FromArgb(128, 200, 10, 10));
            bitmap.Save(path);
        }

        Assert.True(window.TryImportBrushFile(path, out string error), error);

        var brush = window.CurrentBrush;
        Assert.Equal("tip", brush.Name);
        Assert.NotNull(brush.Tip);
        Assert.InRange(brush.TipWidth, 1, CustomBrushLibrary.MaxTipSide);
        Assert.InRange(brush.TipHeight, 1, CustomBrushLibrary.MaxTipSide);
        Assert.Equal(brush.TipWidth * brush.TipHeight, brush.Tip!.Length);
        Assert.Contains(window.CustomBrushPresets, preset => preset.Name == "tip");
        Assert.Equal(history, document.HI);
    }

    [AvaloniaFact]
    public void Editing_Dynamics_Round_Trips_Through_Export_And_The_Per_User_Library()
    {
        using var temp = new TempFolder();
        using var session = new Session();
        var window = session.Window;
        window.CustomBrushStore = new CustomBrushLibrary(temp.Brushes);
        var document = session.Document;
        int history = document.HI;

        var round = BrushPreset.Builtins.Single(preset => preset.Name == "Round");
        var values = BrushDynamicsValues.From(round, 7) with
        {
            Name = "Edited Round",
            GrainPercent = 42,
            ScatterPercent = 150,
            Rotation = -20,
            RotationJitter = 33,
            FollowStroke = true,
            TextureScale = 3.2,
            WetMixPercent = 25,
            TaperPercent = 65,
            DualColor = true,
            StabilizationPercent = 60,
            OpacityPercent = 55,
            SpacingPercent = 12,
        };

        var edited = window.ApplyBrushDynamics(round, values);

        Assert.Equal("Edited Round", edited.Name);
        Assert.Equal(.42f, edited.Grain, 4);
        Assert.Equal(1.5f, edited.Scatter, 4);
        Assert.Equal(-20f, edited.Rotation, 4);
        Assert.Equal(33f, edited.RotationJitter, 4);
        Assert.True(edited.FollowStroke);
        Assert.Equal(3.2f, edited.TextureScale, 4);
        Assert.Equal(.25f, edited.WetMix, 4);
        Assert.Equal(.65f, edited.Taper, 4);
        Assert.True(edited.DualColor);
        Assert.Equal(.60f, edited.Stabilization, 4);
        Assert.Equal(.55f, edited.Opacity, 4);
        Assert.Equal(12, edited.DefaultSpacing);
        Assert.Equal(round.Seed, edited.Seed);
        Assert.True(CustomBrushLibrary.BrushesEquivalent(edited, window.CurrentBrush));

        // The edit is persisted and can be read back from the library folder.
        var stored = new CustomBrushLibrary(temp.Brushes).Load();
        var persisted = Assert.Single(stored, preset => preset.Name == "Edited Round");
        Assert.True(CustomBrushLibrary.BrushesEquivalent(edited, persisted));

        // Exported JSON reloads to an equivalent preset through the shared loader.
        string exported = temp.At("edited-round.json");
        Assert.True(window.TryExportBrushFile(edited, exported, out string error), error);
        var reloaded = BrushPreset.Load(exported);
        Assert.True(CustomBrushLibrary.BrushesEquivalent(edited, reloaded));

        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
    }

    [AvaloniaFact]
    public async Task Brush_Export_Confirms_The_Final_Json_Name_Before_Replacing_It()
    {
        using var temp = new TempFolder();
        using var session = new Session();
        var window = session.Window;
        var brush = BrushPreset.Builtins.First();
        string stem = temp.At("ink"), path = stem + ".json";
        byte[] previous = "existing brush file"u8.ToArray();
        File.WriteAllBytes(path, previous);

        foreach (var (chosen, accept) in new[] { (stem, false), (path, false), (stem, true) })
        {
            var export = window.ExportPickedBrushPresetAsync(brush, chosen);
            Dispatcher.UIThread.RunJobs();
            var prompt = Assert.Single(window.OwnedWindows);
            Assert.Equal("Replace existing brush preset?", prompt.Title);
            Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("ink.json", StringComparison.Ordinal) == true);
            Assert.Equal(previous, File.ReadAllBytes(path));

            Click(prompt, accept ? "OK" : "Cancel");
            await export;
            Assert.Empty(window.OwnedWindows);
            if (!accept) Assert.Equal(previous, File.ReadAllBytes(path));
        }

        Assert.False(File.Exists(stem));
        Assert.True(CustomBrushLibrary.BrushesEquivalent(brush, BrushPreset.Load(path)));
    }

    [AvaloniaFact]
    public async Task Brush_Export_Creates_A_New_Preset_Without_A_Replace_Prompt()
    {
        using var temp = new TempFolder();
        using var session = new Session();
        var brush = BrushPreset.Builtins.First();
        string stem = temp.At("new-ink");

        var export = session.Window.ExportPickedBrushPresetAsync(brush, stem);
        Assert.Empty(session.Window.OwnedWindows);
        await export;
        Assert.False(File.Exists(stem));
        Assert.True(CustomBrushLibrary.BrushesEquivalent(brush, BrushPreset.Load(stem + ".json")));
    }

    [AvaloniaFact]
    public void Cancelling_The_Dynamics_Dialog_Leaves_The_Brush_And_History_Unchanged()
    {
        using var temp = new TempFolder();
        using var session = new Session();
        var window = session.Window;
        window.CustomBrushStore = new CustomBrushLibrary(temp.Brushes);
        var document = session.Document;
        var original = window.CurrentBrush;
        int history = document.HI;

        Task<BrushPreset> edit = window.EditBrushDynamicsAsync();
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        using (dialog.CaptureRenderedFrame()) { }

        Click(dialog, "Cancel");
        Dispatcher.UIThread.RunJobs();

        Assert.True(edit.IsCompleted);
        Assert.Null(edit.Result);
        Assert.Same(original, window.CurrentBrush);
        Assert.Empty(window.CustomBrushPresets);
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
    }

    [AvaloniaFact]
    public void Malformed_And_Oversized_Files_Are_Rejected_Before_Decode()
    {
        using var temp = new TempFolder();
        using var session = new Session();
        var window = session.Window;
        window.CustomBrushStore = new CustomBrushLibrary(temp.Brushes);
        var original = window.CurrentBrush;
        int history = session.Document.HI;

        string malformed = temp.At("broken.json");
        File.WriteAllText(malformed, "{ this is not a brush preset");
        Assert.False(window.TryImportBrushFile(malformed, out string jsonError));
        Assert.False(string.IsNullOrWhiteSpace(jsonError));

        string malformedImage = temp.At("broken.png");
        File.WriteAllBytes(malformedImage, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        Assert.False(window.TryImportBrushFile(malformedImage, out string imageError));
        Assert.False(string.IsNullOrWhiteSpace(imageError));

        // A file over the 2 MiB intake limit is refused on its size, before any decoder runs.
        string oversized = temp.At("huge.png");
        using (var stream = File.Create(oversized))
        {
            stream.SetLength(CustomBrushLibrary.MaxPresetBytes + 1);
        }
        Assert.False(window.TryImportBrushFile(oversized, out string sizeError));
        Assert.True(sizeError.Contains("large", StringComparison.OrdinalIgnoreCase), sizeError);

        string wrongType = temp.At("notes.txt");
        File.WriteAllText(wrongType, "not a brush");
        Assert.False(window.TryImportBrushFile(wrongType, out _));

        Assert.Same(original, window.CurrentBrush);
        Assert.Empty(window.CustomBrushPresets);
        Assert.Equal(history, session.Document.HI);
        Assert.False(session.Document.Dirty);
    }
}
