// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class CommandSearchTests
{
    [AvaloniaFact]
    public void SearchByCategoryInvokesTheRealLayerCommandAndEscapeCancels()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            var dialog = Open(window, view);
            foreach (var query in new[] { "file batch cover variants", "layers effect stack", "layers add editable ink" })
            {
                Search(dialog).Text = query;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, Results(dialog).ItemCount);
            }

            Search(dialog).Text = "layers duplicate";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, Results(dialog).ItemCount);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, view.Document.Layers.Count);

            dialog = Open(window, view);
            Search(dialog).Text = "layers delete";
            Dispatcher.UIThread.RunJobs();
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, view.Document.Layers.Count);
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SkipsDisabledCommandsAndRunsEnabledCommandWithItsParameterOnce()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var menu = window.FindControl<Menu>("EditorMenu")!;
        var testMenu = new MenuItem { Header = "Diagnostics" };
        object observed = null;
        int calls = 0;
        testMenu.Items.Add(new MenuItem { Header = "_Audit Enabled", CommandParameter = "argument",
            Command = new TestCommand(true, value => { observed = value; calls++; }) });
        testMenu.Items.Add(new MenuItem { Header = "_Audit Disabled", Command = new TestCommand(false, _ => calls++) });
        menu.Items.Add(testMenu);
        try
        {
            var dialog = Open(window, view);
            Search(dialog).Text = "diagnostics audit";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, Results(dialog).ItemCount);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, calls);
            Assert.Equal("argument", observed);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TypingInATextBoxDoesNotOpenCommandSearch()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            var text = window.GetVisualDescendants().OfType<TextBox>()
                .First(candidate => candidate.IsEffectivelyVisible && candidate.IsEnabled);
            Assert.True(text.Focus());
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RemappedShortcutOpensAndArrowSelectsTheNextCommand()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var testMenu = new MenuItem { Header = "Diagnostics" };
        var clicked = "";
        foreach (var name in new[] { "Audit Alpha", "Audit Beta" })
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => clicked = name;
            testMenu.Items.Add(item);
        }
        window.FindControl<Menu>("EditorMenu")!.Items.Add(testMenu);
        try
        {
            window.ApplyEditorShortcuts(new Dictionary<string, EditorChord?>
            {
                ["find-command"] = new EditorChord(Key.F7, KeyModifiers.None),
            });
            Dispatcher.UIThread.RunJobs();
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows, child => child.Title == "Find Command");
            Search(dialog).Text = "diagnostics audit";
            Dispatcher.UIThread.RunJobs();
            Search(dialog).Focus();
            dialog.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Audit Beta", clicked);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    private static Window Open(MainWindow owner, DocumentView view)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = owner.CaptureRenderedFrame();
        view.Focus();
        owner.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(owner.OwnedWindows, child => child.Title == "Find Command");
    }

    private static TextBox Search(Window dialog) => dialog.GetVisualDescendants().OfType<TextBox>()
        .Single(input => AutomationProperties.GetName(input) == "Search commands");

    private static ListBox Results(Window dialog) => dialog.GetVisualDescendants().OfType<ListBox>()
        .Single(list => AutomationProperties.GetName(list) == "Command results");

    private sealed class TestCommand(bool enabled, Action<object> execute) : ICommand
    {
        public event EventHandler CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object parameter) => enabled;
        public void Execute(object parameter) => execute(parameter);
    }
}
