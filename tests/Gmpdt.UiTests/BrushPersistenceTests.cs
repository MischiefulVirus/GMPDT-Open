// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class BrushPersistenceTests
{
    [AvaloniaFact]
    public void Single_import_keeps_existing_custom_and_factory_brushes()
    {
        using var test = new LibrarySession();
        var editor = test.Editor;
        string path = Path.Combine(test.Folder, "source.json");
        var first = new BrushPreset("Desk ink", Grain: .15f);
        first.Save(path);
        Assert.True(editor.TryImportBrushFile(path, out var error), error);
        (first with { Name = "DESK INK", Grain = .8f }).Save(path);
        Assert.True(editor.TryImportBrushFile(path, out error), error);

        Assert.Equal("DESK INK (import)", editor.CurrentBrush.Name);
        var persisted = editor.CustomBrushStore.Load();
        Assert.Equal(.15f, persisted.Single(x => x.Name == "Desk ink").Grain);
        Assert.Equal(.8f, persisted.Single(x => x.Name == "DESK INK (import)").Grain);

        var factory = AnimeBrushPresets.All[0];
        factory.Save(path);
        Assert.True(editor.TryImportBrushFile(path, out error), error);
        Assert.Equal(factory.Name + " (import)", editor.CurrentBrush.Name);
    }

    [AvaloniaFact]
    public void Editing_same_custom_updates_it_but_an_unrelated_name_collision_is_not_overwritten()
    {
        using var test = new LibrarySession();
        var editor = test.Editor;
        var original = editor.CurrentBrush;
        var a = editor.ApplyBrushDynamics(original, BrushDynamicsValues.From(original, 5) with { Name = "Fine A" });
        var a2 = editor.ApplyBrushDynamics(a, BrushDynamicsValues.From(a, 6) with { GrainPercent = 73 });
        var b = editor.ApplyBrushDynamics(original, BrushDynamicsValues.From(original, 7) with { Name = "Fine B" });
        var copy = editor.ApplyBrushDynamics(b, BrushDynamicsValues.From(b, 8) with { Name = a2.Name, GrainPercent = 33 });

        Assert.Equal("Fine A (copy)", copy.Name);
        var persisted = editor.CustomBrushStore.Load();
        Assert.Equal(3, persisted.Count);
        Assert.Equal(.73f, persisted.Single(x => x.Name == "Fine A").Grain, 4);
        Assert.Equal(.33f, persisted.Single(x => x.Name == "Fine A (copy)").Grain, 4);
        Assert.Contains(persisted, x => x.Name == "Fine B");
    }

    [AvaloniaFact]
    public void Failed_import_and_failed_Brush_Lab_OK_do_not_change_active_brush_and_edit_can_retry()
    {
        using var test = new LibrarySession();
        var editor = test.Editor;
        var start = editor.CurrentBrush;
        var library = editor.CustomBrushStore;
        File.WriteAllText(library.Folder, "occupied by a file");
        string path = Path.Combine(test.Folder, "source.json");
        (start with { Name = "Pending" }).Save(path);

        Assert.False(editor.TryImportBrushFile(path, out var error));
        Assert.Contains("Could not save", error);
        Assert.Same(start, editor.CurrentBrush);
        Assert.Empty(editor.CustomBrushPresets);

        var work = editor.EditBrushDynamicsAsync();
        var dialog = Assert.Single(editor.OwnedWindows);
        Realize(dialog);
        var name = dialog.GetVisualDescendants().OfType<TextBox>().Single(x => AutomationProperties.GetName(x) == "Name");
        name.Text = "Kept draft";
        var ok = dialog.GetVisualDescendants().OfType<Button>().Single(x => Equals(x.Content, "OK"));
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(work.IsCompleted);
        Assert.True(dialog.IsVisible);
        Assert.Equal("Kept draft", name.Text);
        var warning = dialog.GetVisualDescendants().OfType<TextBlock>().Single(x => AutomationProperties.GetName(x) == "Brush save error");
        Assert.True(warning.IsVisible);
        Assert.Contains("Could not save", warning.Text);
        Assert.Same(start, editor.CurrentBrush);
        Assert.Empty(editor.CustomBrushPresets);
        Assert.Equal("occupied by a file", File.ReadAllText(library.Folder));

        // Unblock storage, then retry without opening a new editor or retyping the draft.
        File.Delete(library.Folder);
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(work.IsCompletedSuccessfully);
        Assert.Same(work.Result, editor.CurrentBrush);
        Assert.Equal("Kept draft", Assert.Single(library.Load()).Name);
    }

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class LibrarySession : IDisposable
    {
        internal string Folder { get; } = Directory.CreateTempSubdirectory("gmpdt-brush-save-").FullName;
        internal MainWindow Editor { get; }
        internal LibrarySession()
        {
            Editor = new MainWindow { CustomBrushStore = new CustomBrushLibrary(Path.Combine(Folder, "library")) };
            Editor.Show();
            Realize(Editor);
        }

        public void Dispose()
        {
            foreach (var dialog in Editor.OwnedWindows.ToArray()) dialog.Close();
            Editor.Close();
            Dispatcher.UIThread.RunJobs();
            Directory.Delete(Folder, recursive: true);
        }
    }
}
