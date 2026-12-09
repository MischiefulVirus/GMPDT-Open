// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class CustomShortcutTests
{
    [Fact]
    public void ValidateReservedAndDuplicateAssignmentsAndAllowMovingFreedBindings()
    {
        var profile = new Dictionary<string, EditorChord?>();
        var brush = EditorShortcuts.Commands.Single(c => c.Id == "brush");
        var pencil = EditorShortcuts.Commands.Single(c => c.Id == "pencil");
        Assert.False(EditorShortcuts.TryStage(profile, pencil, brush.Default, out string error));
        Assert.Contains("already assigned", error);
        Assert.False(EditorShortcuts.TryStage(profile, pencil, new EditorChord(Key.F6, KeyModifiers.None), out error));
        Assert.Contains("reserved", error);
        Assert.False(EditorShortcuts.TryStage(profile, pencil, new EditorChord(Key.Tab, KeyModifiers.Control), out _));
        Assert.False(EditorShortcuts.TryStage(profile, pencil, new EditorChord(Key.Z, KeyModifiers.Control | KeyModifiers.Shift), out _));
        Assert.Empty(profile);
        Assert.True(EditorShortcuts.TryStage(profile, brush, null, out _));
        Assert.True(EditorShortcuts.TryStage(profile, pencil, brush.Default, out _));
        Assert.Equal(brush.Default, EditorShortcuts.Effective(pencil, profile));
        Assert.False(EditorShortcuts.TryStage(profile, brush, brush.Default, out _));
        Assert.Null(EditorShortcuts.Effective(brush, profile));
    }

    [Fact]
    public void ShortcutFileRoundtripsAndRejectsCorruptionWithoutReplacingValidData()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gmpdt-shortcut-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "shortcuts.json");
        try
        {
            var chord = new EditorChord(Key.Q, KeyModifiers.Control);
            EditorShortcutStore.Write(path, new() { ["pencil"] = chord, ["brush"] = null });
            var loaded = EditorShortcutStore.Read(path);
            Assert.Equal(chord, loaded["pencil"]);
            Assert.Null(loaded["brush"]);
            Assert.Throws<ArgumentException>(() => EditorShortcutStore.Write(path, new() { ["pencil"] = new(Key.F6, KeyModifiers.None) }));
            Assert.Equal(chord, EditorShortcutStore.Read(path)["pencil"]);
            Assert.Single(Directory.EnumerateFiles(dir));
            File.WriteAllText(path, "{\"Version\":7,\"Bindings\":{}}");
            Assert.Empty(EditorShortcutStore.Read(path));
            File.WriteAllText(path, new string('x', 17000));
            Assert.Empty(EditorShortcutStore.Read(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [AvaloniaFact]
    public void RealKeyboardUsesRemapAndRestoresOriginalWithoutStealingTextInput()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var toolBox = window.FindControl<ListBox>("ToolBox")!;
            var hex = window.FindControl<TextBox>("PrimaryHex")!;
            window.ApplyEditorShortcuts(new());
            view.Focus();
            Dispatcher.UIThread.RunJobs();
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
            Assert.Equal("Pencil", Tool());
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            Assert.Equal("Paintbrush", Tool());

            var pencil = toolBox.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Pencil");
            Assert.Equal("Pencil (P)", ToolTip.GetTip(pencil));
            window.ApplyEditorShortcuts(new() { ["pencil"] = new(Key.Q, KeyModifiers.None) });
            Assert.Equal("Pencil (Q)", ToolTip.GetTip(pencil));
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
            Assert.Equal("Paintbrush", Tool());
            Assert.True(hex.Focus());
            window.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
            Assert.Equal("Paintbrush", Tool());
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
            Assert.Equal("Pencil", Tool());

            window.ApplyEditorShortcuts(new() { ["fit"] = new(Key.F8, KeyModifiers.None) });
            var fit = window.GetLogicalDescendants().OfType<Menu>().First().Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, "_View")).Items.OfType<MenuItem>()
                .Single(item => Equals(item.Header, "_Best Fit"));
            Assert.Equal(Key.F8, fit.InputGesture.Key);
            window.ApplyEditorShortcuts(new());
            Assert.Equal("Pencil (P)", ToolTip.GetTip(pencil));
            Assert.Equal(Key.B, fit.InputGesture.Key);
            Assert.Equal(KeyModifiers.Control, fit.InputGesture.KeyModifiers);
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.None);
            Assert.Equal("Pencil", Tool());

            string Tool() => AutomationProperties.GetName((ListBoxItem)toolBox.SelectedItem);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ShortcutDialogCapturesStagesAndSavesViaActualWindowInput()
    {
        var owner = new MainWindow();
        owner.Show();
        owner.ApplyEditorShortcuts(new());
        Dictionary<string, EditorChord?> saved = null;
        var dialog = owner.BuildEditorShortcutsDialog(bindings => saved = bindings);
        _ = dialog.ShowDialog(owner);
        try
        {
            Dispatcher.UIThread.RunJobs();
            var commands = dialog.GetLogicalDescendants().OfType<ListBox>().Single();
            commands.SelectedItem = commands.Items.OfType<ListBoxItem>().Single(item => Equals(item.Tag, "brush"));
            Click("Record shortcut");
            dialog.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
            Assert.Null(saved);
            Click("Save");
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(saved);
            Assert.Equal(new EditorChord(Key.Q, KeyModifiers.None), saved["brush"]);

            void Click(string label) => dialog.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        finally
        {
            if (dialog.IsVisible) dialog.Close();
            owner.Close();
        }
    }
}
