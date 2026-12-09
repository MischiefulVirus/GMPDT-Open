// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class ComicPagesParityTests
{
    [Theory]
    [InlineData(0, 1748, 2480)]
    [InlineData(1, 1988, 3075)]
    [InlineData(2, 1080, 1920)]
    public void TemplateUsesWinFormsPixelDimensions(int template, int width, int height) =>
        Assert.Equal(new SD.Size(width, height), MainWindow.ComicPageSize(template));

    [AvaloniaFact]
    public async Task DialogDefaultsAndCancellationLeaveTheExistingPageUnchanged()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var original = view.Document;
            int history = original.HI;
            var pending = window.CreateComicPageAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            var template = Field<ComboBox>(dialog, "Template");
            Assert.Equal(new[] { "A5 at 300 ppi", "US Comic at 300 ppi", "Web page, 1080 × 1920" },
                template.Items.Cast<string>());
            Assert.Equal(0, template.SelectedIndex);
            AssertNumber(dialog, "Panel rows", 3, 1, 12);
            AssertNumber(dialog, "Panel columns", 2, 1, 12);
            AssertNumber(dialog, "Border margin", 55, 10, 400);

            Click(dialog, "Cancel");
            await pending;
            Assert.Same(original, view.Document);
            Assert.Equal(history, original.HI);
            Assert.False(original.Dirty);
            Assert.False(window.ManuscriptGuidesEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task AcceptCreatesOneUndoableBorderLayerAndEnablesScreenOnlyGuides()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var original = view.Document;
            var pending = window.CreateComicPageAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            Field<ComboBox>(dialog, "Template").SelectedIndex = 2;
            Field<NumericUpDown>(dialog, "Panel rows").Value = 2;
            Field<NumericUpDown>(dialog, "Panel columns").Value = 1;
            Field<NumericUpDown>(dialog, "Border margin").Value = 40;

            Click(dialog, "OK");
            await pending;
            var page = view.Document;
            Assert.NotSame(original, page);
            Assert.False(original.Dirty);
            Assert.Equal((1080, 1920), (page.W, page.H));
            Assert.Equal("Comic page", page.Name);
            Assert.Equal(new[] { "Background", "Panel Borders" }, page.Layers.Select(layer => layer.Name));
            Assert.Equal(1, page.Cur);
            Assert.Equal(new[] { "New Image", "Create Comic Page" }, page.Hist.Select(history => history.Name));
            Assert.True(page.Dirty);
            Assert.True(window.ManuscriptGuidesEnabled);
            Assert.Equal(255, page.Active.Bmp.GetPixel(80, 48).A);
            Assert.Equal(255, page.Active.Bmp.GetPixel(80, 968).A);
            Assert.Equal(0, page.Active.Bmp.GetPixel(80, 28).A);
            Assert.Equal(SD.Color.White.ToArgb(), page.Composite().GetPixel(28, 28).ToArgb());

            page.Undo();
            Assert.Single(page.Layers);
            Assert.False(page.Dirty);
        }
        finally
        {
            window.FindControl<DocumentView>("View")?.Document?.MarkSaved();
            window.Close();
        }
    }

    [Fact]
    public void ExportUsesTabOrderCompositeAndNeverOverwritesAnExistingPage()
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-comic-test-");
        try
        {
            using var red = PageWithInk(SD.Color.Red);
            using var blue = PageWithInk(SD.Color.Blue);
            var existing = Path.Combine(directory.FullName, "Page 001.png");
            File.WriteAllText(existing, "original output");

            MainWindow.ExportComicDocuments(new[] { red, blue }, directory.FullName);

            Assert.Equal("original output", File.ReadAllText(existing));
            string first = Assert.Single(Directory.GetFiles(directory.FullName, "Page 001-*.png"));
            string second = Assert.Single(Directory.GetFiles(directory.FullName, "Page 002.png"));
            Assert.Equal(3, Directory.GetFiles(directory.FullName).Length);
            using var redPng = new SD.Bitmap(first);
            using var bluePng = new SD.Bitmap(second);
            Assert.Equal(SD.Color.White.ToArgb(), redPng.GetPixel(0, 0).ToArgb());
            Assert.Equal(SD.Color.Red.ToArgb(), redPng.GetPixel(1, 0).ToArgb());
            Assert.Equal(SD.Color.Blue.ToArgb(), bluePng.GetPixel(1, 0).ToArgb());
            Assert.False(red.Dirty);
            Assert.False(blue.Dirty);
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task DividePanelLeavesTheUnderlyingPageUntouchedAndUndoable()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            int before = document.HI;
            var canceled = window.DivideComicPanelAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            Field<NumericUpDown>(dialog, "Panels").Value = 3;
            Click(dialog, "Cancel");
            await canceled;
            Assert.Equal(before, document.HI);
            Assert.Single(document.Layers);

            var accepted = window.DivideComicPanelAsync();
            Dispatcher.UIThread.RunJobs();
            dialog = Assert.Single(window.OwnedWindows);
            Field<ComboBox>(dialog, "Direction").SelectedIndex = 1;
            Field<NumericUpDown>(dialog, "Gutter (px)").Value = 20;
            Click(dialog, "Apply");
            await accepted;
            Assert.Equal(before + 1, document.HI);
            Assert.Equal("Comic Panel Borders", document.Active.Name);
            Assert.Equal(0, document.Active.Bmp.GetPixel(400, 300).A);
            Assert.Equal(255, document.Active.Bmp.GetPixel(400, 288).A);
            Assert.Equal(255, document.Active.Bmp.GetPixel(400, 311).A);
            Assert.Equal(SD.Color.White.ToArgb(), document.Layers[0].Bmp.GetPixel(400, 288).ToArgb());

            document.Undo();
            Assert.Single(document.Layers);
            Assert.False(document.Dirty);
        }
        finally
        {
            window.FindControl<DocumentView>("View")?.Document?.MarkSaved();
            window.Close();
        }
    }

    [Fact]
    public void PanelDivisionStaysWithinBoundsAndRejectsImpossibleGutters()
    {
        var bounds = new SD.Rectangle(10, 20, 100, 40);
        var panels = MainWindow.GetComicDivision(bounds, horizontal: false, count: 2, gutter: 10, border: 4);
        Assert.Equal(new Avalonia.Rect(12, 22, 41, 36), panels[0]);
        Assert.Equal(new Avalonia.Rect(67, 22, 41, 36), panels[1]);
        Assert.Empty(MainWindow.GetComicDivision(bounds, horizontal: true, count: 2, gutter: 35, border: 4));
    }

    [Fact]
    public void ComicProjectRoundTripsOrderedEditablePagesAndDoesNotReplaceInvalidSaves()
    {
        var directory = Directory.CreateTempSubdirectory("gmpdt-comic-project-test-");
        try
        {
            using var red = PageWithInk(SD.Color.Red);
            using var blue = PageWithInk(SD.Color.Blue);
            red.Name = "Red page";
            blue.Name = "Blue page";
            var path = Path.Combine(directory.FullName, "story.gmpcomic");
            ComicProject.Save(path, new[] { blue, red });
            byte[] original = File.ReadAllBytes(path);
            Assert.Throws<InvalidDataException>(() => ComicProject.Save(path, Array.Empty<Document>()));
            Assert.Equal(original, File.ReadAllBytes(path));

            var restored = ComicProject.Load(path);
            try
            {
                Assert.Equal(new[] { "Blue page", "Red page" }, restored.Select(page => page.Name));
                Assert.All(restored, page => Assert.Null(page.FilePath));
                Assert.All(restored, page => Assert.Equal(new[] { "Background", "Ink" }, page.Layers.Select(layer => layer.Name)));
                Assert.Equal(SD.Color.Blue.ToArgb(), restored[0].Layers[1].Bmp.GetPixel(1, 0).ToArgb());
                Assert.Equal(SD.Color.Red.ToArgb(), restored[1].Layers[1].Bmp.GetPixel(1, 0).ToArgb());
                Assert.All(restored, page => Assert.False(page.Dirty));
            }
            finally { foreach (var page in restored) page.Dispose(); }

            using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update))
            {
                zip.GetEntry("comic.json")!.Delete();
                using var writer = new StreamWriter(zip.CreateEntry("comic.json").Open());
                writer.Write("""{"Version":1,"Pages":[{"Name":"Blue page","Width":2,"Height":1,"Layers":1},{"Name":"Red page","Width":2,"Height":1,"Layers":2}]}""");
            }
            Assert.Throws<InvalidDataException>(() => ComicProject.Load(path));
        }
        finally { directory.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public async Task ComicOrganizerReordersAndExcludesTabsWithoutClosingThem()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var view = window.FindControl<DocumentView>("View")!;
            var first = view.Document;
            first.Name = "First";
            JsonAutomation(window, "new_image", new { width = 8, height = 8 });
            var second = view.Document;
            Assert.NotSame(first, second);
            second.Name = "Second";
            JsonAutomation(window, "new_image", new { width = 8, height = 8 });
            view.Document.Name = "Scratch tab";

            var pending = window.OrganizeComicProjectAsync();
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            var order = Field<ListBox>(dialog, "Comic page order");
            order.SelectedIndex = 2;
            Click(dialog, "Remove");
            order.SelectedIndex = 1;
            Click(dialog, "Move Up");
            Click(dialog, "Save As…");
            var ordered = await pending;
            Assert.Equal(new[] { second, first }, ordered);
            Assert.Equal(3, JsonAutomation(window, "get_state", new { }).GetProperty("tabs").GetArrayLength());
        }
        finally { window.Close(); }
    }

    private static System.Text.Json.JsonElement JsonAutomation(MainWindow window, string command, object args) =>
        System.Text.Json.JsonSerializer.SerializeToElement(window.ExecuteAutomation(command,
            System.Text.Json.JsonSerializer.SerializeToElement(args)));

    private static Document PageWithInk(SD.Color ink)
    {
        var page = new Document(2, 1, white: true);
        var layer = new Layer(2, 1, "Ink");
        layer.Bmp.SetPixel(1, 0, ink);
        page.Layers.Add(layer);
        page.Commit("Ink");
        page.MarkSaved();
        return page;
    }

    private static T Field<T>(Window dialog, string label) where T : Control =>
        Assert.Single(dialog.GetVisualDescendants().OfType<T>(), input => AutomationProperties.GetName(input) == label);

    private static void AssertNumber(Window dialog, string label, decimal value, decimal minimum, decimal maximum)
    {
        var control = Field<NumericUpDown>(dialog, label);
        Assert.Equal((value, minimum, maximum), (control.Value ?? -1, control.Minimum, control.Maximum));
    }

    private static void Click(Window dialog, string label)
    {
        var button = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, label));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
