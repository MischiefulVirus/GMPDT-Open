// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, MenuItem> shortcutMenus = new(StringComparer.Ordinal);
    private readonly List<(ListBoxItem Item, EditorShortcut Command, string DefaultTip)> shortcutToolTips = new();
    private Dictionary<string, EditorChord?> shortcutOverrides = new(StringComparer.Ordinal);
    private Dictionary<EditorChord, string> remappedChords = new();
    private string shortcutPath;
    private bool shortcutDialogOpen;

    private void InitializeCustomShortcuts()
    {
        var mainMenu = this.GetLogicalDescendants().OfType<Menu>().FirstOrDefault();
        if (mainMenu == null) return;
        var editMenu = mainMenu.Items.OfType<MenuItem>().FirstOrDefault(item => Equals(item.Header, "_Edit"));
        if (editMenu == null) return;

        var commands = EditorShortcuts.Commands.Where(c => c.Menu).ToDictionary(c => c.Default);
        foreach (var menu in EnumerateShortcutItems(mainMenu.Items.OfType<MenuItem>()))
            if (menu.InputGesture is KeyGesture gesture &&
                commands.TryGetValue(new EditorChord(gesture.Key, gesture.KeyModifiers), out var command))
                shortcutMenus.TryAdd(command.Id, menu);

        if (this.FindControl<ListBox>("ToolBox") is ListBox tools)
            foreach (var item in tools.Items.OfType<ListBoxItem>())
                if (ToolTip.GetTip(item) is string tip && tip.Length > 3 && tip[^1] == ')' &&
                    tip[^3] == '(' && Enum.TryParse<Key>(tip[^2..^1], out var key) &&
                    EditorShortcuts.Commands.FirstOrDefault(c => !c.Menu && c.Default.Key == key) is EditorShortcut toolCommand)
                    shortcutToolTips.Add((item, toolCommand, tip));

        var shortcutItem = new MenuItem { Header = "Keyboard _Shortcuts…" };
        AutomationProperties.SetName(shortcutItem, "Keyboard Shortcuts");
        shortcutItem.Click += async (_, _) => await ShowEditorShortcutsAsync();
        editMenu.Items.Add(shortcutItem);

        string configDirectory = StudioProfileStore.ResolveDirectory();
        shortcutPath = configDirectory == null ? null : Path.Combine(configDirectory, "keyboard-shortcuts.json");
        ApplyEditorShortcuts(EditorShortcutStore.Read(shortcutPath));
        AddHandler(KeyDownEvent, OnRemappedEditorKeyDown, RoutingStrategies.Tunnel);
    }

    private static IEnumerable<MenuItem> EnumerateShortcutItems(IEnumerable<MenuItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in EnumerateShortcutItems(item.Items.OfType<MenuItem>())) yield return child;
        }
    }

    internal void ApplyEditorShortcuts(Dictionary<string, EditorChord?> overrides)
    {
        if (!EditorShortcuts.Validate(overrides, out string error)) throw new ArgumentException(error, nameof(overrides));
        shortcutOverrides = new(overrides, StringComparer.Ordinal);
        remappedChords = shortcutOverrides.Where(row => row.Value.HasValue)
            .ToDictionary(row => row.Value.GetValueOrDefault(), row => row.Key);
        foreach (var command in EditorShortcuts.Commands)
            if (shortcutMenus.TryGetValue(command.Id, out var item))
            {
                var effective = EditorShortcuts.Effective(command, shortcutOverrides);
                var current = item.InputGesture is KeyGesture gesture ? new EditorChord(gesture.Key, gesture.KeyModifiers) : (EditorChord?)null;
                if (current != effective) item.InputGesture = effective?.Gesture;
            }
        foreach (var (item, command, defaultTip) in shortcutToolTips)
        {
            if (!shortcutOverrides.TryGetValue(command.Id, out var chord))
                ToolTip.SetTip(item, defaultTip);
            else
            {
                string name = AutomationProperties.GetName(item);
                ToolTip.SetTip(item, chord is EditorChord key ? $"{name} ({key})" : name);
            }
        }
    }

    private void OnRemappedEditorKeyDown(object sender, KeyEventArgs e)
    {
        // With no overrides the editor's legacy routing is wholly unchanged.
        if (shortcutOverrides.Count == 0 || e.Handled || ShortcutFocusIsTextInput(e.Source)) return;
        var chord = new EditorChord(e.Key, e.KeyModifiers);
        if (remappedChords.TryGetValue(chord, out string id))
        {
            e.Handled = true;
            RunRemappedEditorShortcut(id);
        }
        else if (EditorShortcuts.LegacyCommand(chord) is string legacy && shortcutOverrides.ContainsKey(legacy))
            e.Handled = true; // A reassigned (or removed) command must not also run on its former keys.
    }

    private static bool ShortcutFocusIsTextInput(object source) =>
        source is TextBox or NumericUpDown or ComboBox ||
        source is Visual visual && visual.GetVisualAncestors().Any(ancestor => ancestor is TextBox or NumericUpDown or ComboBox);

    private void RunRemappedEditorShortcut(string id)
    {
        if (ActivePrecisionPane != null && !IsPrecisionSharedCommand(id)) return;
        switch (id)
        {
            case "new": OnNew(this, null); break;
            case "open": OnOpen(this, null); break;
            case "save": OnSave(this, null); break;
            case "save-as": OnSaveAs(this, null); break;
            case "close": OnCloseDocument(this, null); break;
            case "undo": Undo(); break;
            case "redo": Redo(); break;
            case "cut": CopySelection(cut: true); break;
            case "copy": CopySelection(cut: false); break;
            case "copy-merged": CopySelection(cut: false, merged: true); break;
            case "paste": PasteClipboard(0); break;
            case "paste-layer": PasteClipboard(1); break;
            case "paste-image": PasteClipboard(2); break;
            case "select-all": OnSelectAll(this, null); break;
            case "deselect": Deselect(); break;
            case "invert-selection": OnInvertSelection(this, null); break;
            case "zoom-in": OnZoomIn(this, null); break;
            case "zoom-out": OnZoomOut(this, null); break;
            case "fit": OnFit(this, null); break;
            case "actual": OnActualSize(this, null); break;
            case "crop": OnCropSelection(this, null); break;
            case "resize": OnResize(this, null); break;
            case "canvas-size": OnCanvasSize(this, null); break;
            case "add-layer": OnAddLayer(this, null); break;
            case "duplicate-layer": OnDuplicateLayer(this, null); break;
            case "merge-layer": OnMergeDown(this, null); break;
            case "brush": SelectTool((int)PaintTool.Brush); break;
            case "eraser": SelectTool((int)PaintTool.Eraser); break;
            case "pencil": SelectTool((int)PaintTool.Pencil); break;
            case "bucket": SelectTool((int)PaintTool.PaintBucket); break;
            case "gradient": SelectTool((int)PaintTool.Gradient); break;
            case "picker": SelectTool((int)PaintTool.ColorPicker); break;
            case "rect-select": SelectTool((int)PaintTool.RectSelect); break;
            case "zoom": SelectTool((int)PaintTool.Zoom); break;
            case "pan": SelectTool((int)PaintTool.Pan); break;
            case "cycle-selection": SelectTool((int)NextSelectionTool()); break;
            case "cycle-move": SelectTool((int)NextMoveTool()); break;
            case "recolor": SelectTool((int)PaintTool.Recolor); break;
            case "clone": SelectTool((int)PaintTool.CloneStamp); break;
            case "text": SelectTool((int)PaintTool.Text); break;
            case "cycle-shapes": SelectTool((int)ShapeTools[(Array.IndexOf(ShapeTools, tool) + 1) % ShapeTools.Length]); break;
        }
    }

    internal async Task ShowEditorShortcutsAsync()
    {
        if (shortcutDialogOpen || windowClosed) return;
        shortcutDialogOpen = true;
        try { await BuildEditorShortcutsDialog().ShowDialog(this); }
        finally { shortcutDialogOpen = false; }
    }

    internal Window BuildEditorShortcutsDialog(Action<Dictionary<string, EditorChord?>> saveOverride = null)
    {
        var staged = new Dictionary<string, EditorChord?>(shortcutOverrides, StringComparer.Ordinal);
        EditorShortcut capture = null;
        var dialog = new Window
        {
            Title = "Keyboard Shortcuts", Width = 540, Height = 475, MinWidth = 500, MinHeight = 395,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        var bindings = new ListBox { SelectionMode = Avalonia.Controls.SelectionMode.Single };
        AutomationProperties.SetName(bindings, "Shortcut commands");
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
        var record = new Button { Content = "Record shortcut" };
        var disable = new Button { Content = "Unassign" };
        var reset = new Button { Content = "Reset selected" };
        var resetAll = new Button { Content = "Reset all" };
        var apply = new Button { Content = "Save", IsDefault = true, MinWidth = 75 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 75 };
        var heading = new TextBlock
        {
            Text = "Select a command, click Record shortcut, then press the new key combination.",
            TextWrapping = TextWrapping.Wrap,
        };
        var tools = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 7, LineSpacing = 4,
            Children = { record, disable, reset, resetAll } };
        var footer = new StackPanel
        {
            Spacing = 7, Children =
            {
                tools, notice,
                new StackPanel { Spacing = 7, Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right, Children = { apply, cancel } },
            },
        };
        var grid = new Grid { Margin = new Thickness(14), RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        Grid.SetRow(bindings, 1); Grid.SetRow(footer, 2);
        grid.Children.Add(heading); grid.Children.Add(bindings); grid.Children.Add(footer);
        dialog.Content = grid;

        void Refresh(string keepId = null)
        {
            keepId ??= (bindings.SelectedItem as ListBoxItem)?.Tag as string;
            bindings.Items.Clear();
            foreach (var command in EditorShortcuts.Commands)
            {
                var binding = EditorShortcuts.Effective(command, staged)?.ToString() ?? "Unassigned";
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12,
                    Children = { new TextBlock { Text = command.Label, TextTrimming = TextTrimming.CharacterEllipsis } } };
                var keyLabel = new TextBlock { Text = binding };
                Grid.SetColumn(keyLabel, 1);
                row.Children.Add(keyLabel);
                var item = new ListBoxItem { Content = row, Tag = command.Id };
                AutomationProperties.SetName(item, command.Label + ", " + binding);
                bindings.Items.Add(item);
                if (keepId == command.Id) bindings.SelectedItem = item;
            }
            if (bindings.SelectedItem == null && bindings.ItemCount > 0) bindings.SelectedIndex = 0;
        }

        EditorShortcut Selected() => bindings.SelectedItem is ListBoxItem row && row.Tag is string id
            ? EditorShortcuts.Commands.First(c => c.Id == id) : null;

        void Set(EditorShortcut command, EditorChord? chord)
        {
            if (command == null) return;
            if (!EditorShortcuts.TryStage(staged, command, chord, out string error))
            {
                notice.Text = error;
                return;
            }
            Refresh(command.Id);
            notice.Text = chord is EditorChord key ? $"{command.Label}: {key}" : $"{command.Label}: Unassigned";
        }

        record.Click += (_, _) =>
        {
            capture = Selected();
            if (capture == null) return;
            record.Focus();
            notice.Text = $"Recording {capture.Label}. Press the shortcut, or Esc to stop recording.";
        };
        disable.Click += (_, _) => { capture = null; Set(Selected(), null); };
        reset.Click += (_, _) =>
        {
            capture = null;
            if (Selected() is EditorShortcut command) Set(command, command.Default);
        };
        resetAll.Click += (_, _) =>
        {
            capture = null; staged.Clear(); Refresh(); notice.Text = "All defaults restored. Save to apply them.";
        };
        cancel.Click += (_, _) => dialog.Close();
        apply.Click += async (_, _) =>
        {
            capture = null;
            try
            {
                if (saveOverride == null)
                {
                    EditorShortcutStore.Write(shortcutPath, staged);
                    ApplyEditorShortcuts(staged);
                }
                else saveOverride(staged);
                dialog.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                await Dialogs.Info(dialog, "Could not save shortcuts", ex.Message);
            }
        };
        dialog.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (capture == null) return;
            e.Handled = true;
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
                Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            var command = capture;
            capture = null;
            if (e.Key == Key.Escape) notice.Text = "Recording cancelled.";
            else Set(command, new EditorChord(e.Key, e.KeyModifiers));
        }, RoutingStrategies.Tunnel);
        Refresh();
        return dialog;
    }
}
