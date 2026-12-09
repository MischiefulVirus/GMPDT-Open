// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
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

public sealed class EditableComicPanelTests
{
    [AvaloniaFact]
    public async Task BorderEditorPreviewsGeometryRejectsOffPageAndOnlyCommitsOnApply()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var page = window.FindControl<DocumentView>("View")!.Document;
            MainWindow.CommitComicDivision(page, new[] { new Rect(40, 40, 100, 80), new Rect(155, 40, 100, 80) }, 4);
            int revision = page.HI;
            var original = page.Active.Settings.ComicPanels;
            Assert.Equal(255, page.Active.Bmp.GetPixel(55, 40).A);

            var work = window.EditComicPanelBordersAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            var x = ByName<NumericUpDown>(dialog, "Panel X (px)");
            var preview = ByName<ComicPanelEditorPreview>(dialog, "Panel border preview");
            x.Value = page.W - 10;
            Assert.False(FindButton(dialog, "Apply").IsEnabled);
            x.Value = 15;
            ByName<NumericUpDown>(dialog, "Panel Y (px)").Value = 90;
            Assert.True(FindButton(dialog, "Apply").IsEnabled);
            Assert.Equal(new ComicPanelBounds(15, 90, 100, 80), preview.PreviewLayout.Panels[0]);
            Assert.Same(original, page.Active.Settings.ComicPanels);
            Assert.Equal(revision, page.HI);
            Click(dialog, "Cancel");
            await work;
            Assert.Equal(revision, page.HI);
            Assert.Same(original, page.Active.Settings.ComicPanels);

            work = window.EditComicPanelBordersAsync();
            Dispatcher.UIThread.RunJobs();
            dialog = Assert.Single(window.OwnedWindows);
            Realize(dialog);
            ByName<NumericUpDown>(dialog, "Panel Y (px)").Value = 70;
            Click(dialog, "Add panel");
            Assert.Equal(3, ByName<ComicPanelEditorPreview>(dialog, "Panel border preview").PreviewLayout.Panels.Length);
            Click(dialog, "Remove panel");
            ByName<NumericUpDown>(dialog, "All borders (px)").Value = 8;
            Click(dialog, "Apply");
            await work;

            Assert.Equal(revision + 1, page.HI);
            Assert.Equal(8, page.Active.Settings.ComicPanels.Border);
            Assert.Equal(70, page.Active.Settings.ComicPanels.Panels[0].Y);
            Assert.Equal(0, page.Active.Bmp.GetPixel(55, 40).A);
            Assert.Equal(255, page.Active.Bmp.GetPixel(55, 70).A);
            Assert.Equal(SD.Color.White.ToArgb(), page.Layers[0].Bmp.GetPixel(55, 70).ToArgb());
            page.Undo();
            Assert.Equal(255, page.Active.Bmp.GetPixel(55, 40).A);
            Assert.Equal(original.Panels, page.Active.Settings.ComicPanels.Panels);
            page.Redo();
            Assert.Equal(70, page.Active.Settings.ComicPanels.Panels[0].Y);
        }
        finally
        {
            window.FindControl<DocumentView>("View")?.Document?.MarkSaved();
            window.Close();
        }
    }

    [Fact]
    public void ComicProjectPreservesEditableTopLayerAndKeepsRasterFallback()
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-panel-layout-");
        try
        {
            var path = Path.Combine(directory.FullName, "comic.gmpcomic");
            using var page = new Document(120, 100, white: true);
            MainWindow.CommitComicDivision(page, new[] { new Rect(8, 15, 65, 71) }, 3);
            var updated = new ComicPanelLayout(5, new[] { new ComicPanelBounds(19.5, 18, 65.25, 72) });
            Assert.True(MainWindow.ReplaceComicPanelLayout(page, updated));
            Assert.False(MainWindow.ReplaceComicPanelLayout(page, updated));
            var expected = Px.Get(page.Active.Bmp);
            ComicProject.Save(path, new[] { page });

            using var opened = Assert.Single(ComicProject.Load(path));
            Assert.Equal(updated.Border, opened.Active.Settings.ComicPanels.Border);
            Assert.Equal(updated.Panels, opened.Active.Settings.ComicPanels.Panels);
            Assert.Equal(expected, Px.Get(opened.Active.Bmp));
            Assert.True(MainWindow.ReplaceComicPanelLayout(opened, new ComicPanelLayout(4, updated.Panels)));
            opened.Active.Bmp.SetPixel(10, 10, SD.Color.Magenta);
            opened.Commit("Paint");
            Assert.Null(opened.Active.Settings.ComicPanels);
            opened.Undo();
            Assert.NotNull(opened.Active.Settings.ComicPanels);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void InvalidOptionalGeometryLoadsAsOrdinaryRaster()
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-invalid-panel-layout-");
        try
        {
            var path = Path.Combine(directory.FullName, "page.ora");
            using var page = new Document(120, 100, white: true);
            MainWindow.CommitComicDivision(page, new[] { new Rect(8, 15, 65, 71) }, 3);
            var savedPixels = Px.Get(page.Active.Bmp);
            page.Active.Settings = page.Active.Settings with
            {
                ComicPanels = new ComicPanelLayout(5, new[] { new ComicPanelBounds(70, 18, 65, 72) }),
            };
            Ora.Save(page, path);
            using var reopened = Ora.Load(path);
            Assert.Null(reopened.Active.Settings.ComicPanels);
            Assert.Equal(savedPixels, Px.Get(reopened.Active.Bmp));
        }
        finally { directory.Delete(recursive: true); }
    }

    private static T ByName<T>(Window dialog, string name) where T : Control =>
        dialog.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetName(control) == name);

    private static Button FindButton(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, name));

    private static void Click(Window dialog, string name) => FindButton(dialog, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }
}
