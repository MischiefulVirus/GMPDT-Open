// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private readonly List<HighDepthPngWindow> precisionWindows = new();

    private void InitializeHighDepthPngTool()
    {
        var fileMenu = this.GetLogicalDescendants().OfType<MenuItem>().FirstOrDefault(i => Equals(i.Header, "_File"));
        if (fileMenu == null) return;
        var item = new MenuItem { Header = "16-bit _PNG Tool…" };
        AutomationProperties.SetName(item, "16-bit PNG Tool");
        item.Click += (_, _) =>
        {
            if (precisionWindows.LastOrDefault() is { } current) { current.Activate(); return; }
            CreatePrecisionWindow().Show(this);
        };
        // Keep the normal editor input paths unchanged; this separate tool never opens a Document.
        int index = Math.Min(2, fileMenu.Items.Count);
        fileMenu.Items.Insert(index, item);
        var newPrecision = new MenuItem { Header = "_New 16-bit Document…" };
        AutomationProperties.SetName(newPrecision, "New 16-bit Document");
        newPrecision.Click += async (_, _) =>
        {
            if (CreatePrecisionTab() is { } pane) await pane.CreateCanvasAsync();
        };
        fileMenu.Items.Insert(index, newPrecision);
    }
    private HighDepthPngWindow CreatePrecisionWindow()
    {
        var window = new HighDepthPngWindow(() => CurrentPenPressureSettings, CanvasSurround);
        precisionWindows.Add(window);
        window.Closed += (_, _) => precisionWindows.Remove(window);
        return window;
    }

    internal async Task<bool> TryOpenPrecisionPathAsync(string path)
    {
        bool precision = await Task.Run(() => DocumentIo.IsPrecisionPath(path));
        if (!precision) return false;
        if (windowClosed) return true;

        var (project, target) = await Task.Run(() => HighDepthPngPane.OpenProjectPath(path));
        if (windowClosed) return true;
        OpenPrecisionTab(project, Path.GetFileName(path), target);
        return true;
    }

}

internal sealed class HighDepthPngWindow : Window
{
    private bool askingToClose;
    internal HighDepthPngPane Pane { get; }

    internal HighDepthPngWindow(Func<PenPressureSettings>? pressureSettings = null, CanvasSurroundMenu? surroundMenu = null)
    {
        Title = "16-bit PNG Tool";
        Width = 820;
        Height = 685;
        MinWidth = 420;
        MinHeight = 285;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = Pane = new HighDepthPngPane(this, pressureSettings, surroundMenu);
        Closing += async (_, e) =>
        {
            if (e.IsProgrammatic || !Pane.NeedsOwnerCloseCheck || e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            if (askingToClose || Pane.IsBusy) return;
            askingToClose = true;
            try { if (await Pane.ConfirmOwnerCloseAsync()) Close(); }
            finally { askingToClose = false; }
        };
        Closed += (_, _) => Pane.Dispose();
    }

    internal string InspectedValues => Pane.InspectedValues;
    internal HighDepthProject? CurrentProject => Pane.CurrentProject;
    internal bool HasUnsavedChanges => Pane.HasUnsavedChanges;
    internal bool NeedsOwnerCloseCheck => Pane.NeedsOwnerCloseCheck;
    internal Task<bool> ConfirmOwnerCloseAsync() => Pane.ConfirmOwnerCloseAsync();
    internal void SetImage(HighDepthPng image, string name) => Pane.SetImage(image, name);
    internal void SetProject(HighDepthProject project, string name) => Pane.SetProject(project, name);
    internal void InspectPixel(int x, int y) => Pane.InspectPixel(x, y);
    internal Task ApplyLevels() => Pane.ApplyLevels();
    internal static HighDepthProject ReadProjectPath(string path) => HighDepthPngPane.ReadProjectPath(path);
}
