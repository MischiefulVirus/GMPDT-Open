// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia;

namespace PaintClone;

public sealed partial class MainWindow
{
    internal CanvasSurroundMenu CanvasSurround { get; private set; }

    private void InitializeCanvasSurround(string preferencePath)
    {
        CanvasSurround = new CanvasSurroundMenu(new CanvasSurroundPreference(preferencePath),
            () => CurrentEditorTheme[EditorThemeRole.Canvas]);
        CanvasSurround.Attach(view, point =>
            doc != null && !HasCanvasDraft && !painting && !selecting && !panning && !spaceDown &&
            tool != PaintTool.Pan && new Rect(view.Bounds.Size).Contains(point) &&
            !view.ImageRect.Contains(point) ? doc : null);
        CanvasSurround.Changed += ApplyCanvasSurround;
        ApplyCanvasSurround();
    }

    private void ApplyCanvasSurround()
    {
        var brush = CanvasSurround.BrushOverride;
        view.SurroundOverride = brush;
        foreach (var tab in workspaceTabs.OfType<PrecisionTab>()) tab.Pane.ApplyCanvasSurround(brush);
        foreach (var window in precisionWindows) window.Pane.ApplyCanvasSurround(brush);
    }
}
