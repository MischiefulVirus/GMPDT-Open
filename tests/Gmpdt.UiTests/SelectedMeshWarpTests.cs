// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class SelectedMeshWarpTests
{
    [AvaloniaFact]
    public async Task ConfiguresIndependentKnotRowsAndKeepsTransparentSelectedWarpBounded()
    {
        using var session = new Session();
        var doc = session.Document;
        var window = session.Window;
        var configure = window.ConfigureMeshWarp();
        var modal = Assert.Single(window.OwnedWindows);
        Assert.Equal(true, Field<CheckBox>(modal, "Selected pixels only").IsChecked);
        Field<NumericUpDown>(modal, "Knot columns").Value = 5;
        Field<NumericUpDown>(modal, "Knot rows").Value = 4;
        Click(modal, "Start Warp");
        await configure;

        var draft = Assert.IsType<WarpCanvasEdit>(window.WarpEdit);
        Assert.True(draft.SelectionOnly);
        Assert.Equal(5, draft.Columns);
        Assert.Equal(4, draft.Rows);
        Assert.Equal(20, draft.Knots.Length);
        Assert.Equal(new SD.PointF(100, 100), draft.Knots[0]);
        Assert.Equal(new SD.PointF(140, 132), draft.Knots[19]);
        Assert.True(window.NudgeWarp(KeyModifiers.Control, Key.Right));
        Assert.Equal(session.History, doc.HI);
        Assert.Equal(session.Original, Px.Get(doc.Active.Bmp));
        session.Key(PhysicalKey.Enter);
        Assert.False(window.HasWarp);
        Assert.Equal(session.History + 1, doc.HI);
        Assert.Equal("Mesh Warp Selected Pixels", doc.Hist[doc.HI].Name);

        var edited = Px.Get(doc.Active.Bmp);
        Assert.Equal(0, edited[104 * doc.W + 104]);
        Assert.Equal(127, (int)(edited[106 * doc.W + 106] >>> 24)); // feathered residual
        Assert.Equal(SD.Color.Red.ToArgb(), edited[106 * doc.W + 116]);
        Assert.Equal(SD.Color.Lime.ToArgb(), edited[106 * doc.W + 117]); // zero-coverage hole
        Assert.All(Enumerable.Range(0, edited.Length).Where(i => session.Selection[i] == 0),
            i => Assert.Equal(session.Original[i], edited[i]));
        Assert.Same(session.AttachedMask, doc.Active.RasterMask);
        Assert.Equal(session.Selection, doc.Mask);

        doc.Undo();
        Assert.Equal(session.History, doc.HI);
        Assert.Equal(session.Original, Px.Get(doc.Active.Bmp));
        Assert.False(doc.Dirty);
    }

    [AvaloniaFact]
    public async Task EscapeDropsTheRubberSheetWithoutWritingAnyPixels()
    {
        using var session = new Session();
        var window = session.Window;
        var settings = window.ConfigureMeshWarp();
        var dialog = Assert.Single(window.OwnedWindows);
        Click(dialog, "Cancel");
        await settings;
        Assert.False(window.HasWarp);

        window.StartWarp(false, 7, 3, selectionOnly: true);
        Assert.True(window.WarpPress(new SD.PointF(100, 100)));
        window.WarpMove(new SD.PointF(114, 112));
        window.WarpRelease(new SD.PointF(114, 112));
        session.Key(PhysicalKey.Escape);
        Assert.False(window.HasWarp);
        Assert.Equal(session.History, session.Document.HI);
        Assert.Equal(session.Original, Px.Get(session.Document.Active.Bmp));
        Assert.Same(session.AttachedMask, session.Document.Active.RasterMask);
    }

    private static T Field<T>(Window dialog, string name) where T : Control => dialog.GetVisualDescendants()
        .OfType<T>().Single(field => AutomationProperties.GetName(field) == name);

    private static void Click(Window dialog, string text) => dialog.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, text)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; } = new();
        internal Document Document { get; }
        internal int[] Original { get; }
        internal byte[] Selection { get; }
        internal byte[] AttachedMask { get; }
        internal int History { get; }

        internal Session()
        {
            Window.Show();
            var canvas = Window.FindControl<DocumentView>("View")!;
            Document = canvas.Document;
            Selection = new byte[Document.W * Document.H];
            AttachedMask = Enumerable.Repeat((byte)255, Selection.Length).ToArray();
            var pixels = Px.Get(Document.Active.Bmp);
            int Index(int x, int y) => y * Document.W + x;
            for (int y = 100; y < 132; y++)
                for (int x = 100; x < 140; x++)
                {
                    pixels[Index(x, y)] = 0;
                    Selection[Index(x, y)] = 255;
                }
            for (int y = 103; y < 111; y++)
                for (int x = 103; x < 111; x++)
                    pixels[Index(x, y)] = SD.Color.Red.ToArgb();
            Selection[Index(106, 106)] = 128;
            Selection[Index(117, 106)] = 0;
            AttachmentAt(117, 106, 137);
            pixels[Index(117, 106)] = SD.Color.Lime.ToArgb();
            Px.Set(Document.Active.Bmp, pixels);
            Document.SetSelection(Selection, SelMode.Replace);
            Document.Active.RasterMask = AttachedMask;
            Document.Commit("Fixture");
            Document.MarkSaved();
            canvas.Fit();
            canvas.Focus();
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Original = Px.Get(Document.Active.Bmp);
            History = Document.HI;

            void AttachmentAt(int x, int y, byte value) => AttachedMask[Index(x, y)] = value;
        }

        internal void Key(PhysicalKey key)
        {
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            Window.CancelWarp();
            foreach (var child in Window.OwnedWindows.ToArray()) child.Close();
            Window.Close();
        }
    }
}
