// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class ComicPressTests
{
    [Fact]
    public void CoverDefinesSpineAndCropBoxesAndSurvivesComicProjectSave()
    {
        var layout = ComicPressLayout.Cover(100, 160, 15, 5, 4, 350);
        Assert.Equal(225, layout.Width);
        Assert.Equal(170, layout.Height);
        Assert.Equal(100, layout.FaceWidth);
        Assert.Equal(new SD.Rectangle(5, 5, 215, 160), layout.Bounds(ComicPressRegion.Trim));
        Assert.Equal(new SD.Rectangle(9, 9, 207, 152), layout.Bounds(ComicPressRegion.Safe));
        Assert.Throws<ArgumentException>(() => ComicPressLayout.Cover(100, 160, 15, 5, 50, 350));
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".gmpcomic");
        using var doc = new Document(layout.Width, layout.Height, true);
        try
        {
            ComicPressLayout.Set(doc, layout);
            ComicProject.Save(path, new[] { doc });
            var restored = Assert.Single(ComicProject.Load(path));
            using (restored) Assert.Equal(layout, ComicPressLayout.Find(restored));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void PrintPngRetainsCropPixelsAndWritesDensityWithoutEditingDocument()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
        var layout = new ComicPressLayout(24, 30, 4, 3, 300);
        using var doc = new Document(layout.Width, layout.Height, true);
        try
        {
            doc.Active.Bmp.SetPixel(4, 4, SD.Color.Fuchsia);
            doc.Active.Bmp.SetPixel(3, 3, SD.Color.Blue);
            doc.Touch();
            doc.Commit("Ink");
            doc.MarkSaved();
            int history = doc.HI;
            using var rendered = layout.Render(doc, ComicPressRegion.Trim);
            Assert.Equal(new SD.Size(16, 22), rendered.Size);
            Assert.Equal(SD.Color.Fuchsia.ToArgb(), rendered.GetPixel(0, 0).ToArgb());
            ComicPressLayout.WritePrintPng(rendered, 300, path);
            byte[] data = File.ReadAllBytes(path);
            Assert.True(data.AsSpan(37, 4).SequenceEqual("pHYs"u8));
            Assert.Equal(11811u, BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(41, 4)));
            Assert.Equal(11811u, BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(45, 4)));
            Assert.Equal(1, data[49]);
            using var decoded = new SD.Bitmap(path);
            Assert.Equal(rendered.Size, decoded.Size);
            Assert.Equal(SD.Color.Fuchsia.ToArgb(), decoded.GetPixel(0, 0).ToArgb());
            Assert.Equal(SD.Color.Blue.ToArgb(), doc.Active.Bmp.GetPixel(3, 3).ToArgb());
            Assert.Equal(history, doc.HI);
            Assert.False(doc.Dirty);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task CreatesEditableSpreadWithScreenOnlyGuidesFromDialog()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var creating = window.CreateComicCoverAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Set("Cover face width (px)", 100);
            Set("Cover height (px)", 140);
            Set("Spine width (px)", 15);
            Set("Outer bleed (px)", 5);
            Set("Safe inset (px)", 4);
            dialog.GetVisualDescendants().OfType<Button>().Single(x => Equals(x.Content, "Create"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await creating;
            var doc = window.FindControl<DocumentView>("View")!.Document;
            Assert.Equal(225, doc.W);
            Assert.Equal(150, doc.H);
            Assert.True(window.ManuscriptGuidesEnabled);
            Assert.Equal(15, ComicPressLayout.Find(doc).Spine);
            Assert.Single(doc.Layers);
            Assert.Equal(SD.Color.White.ToArgb(), doc.Active.Bmp.GetPixel(5, 5).ToArgb());
            doc.MarkSaved();
            void Set(string name, decimal value) => dialog.GetVisualDescendants().OfType<NumericUpDown>()
                .Single(x => AutomationProperties.GetName(x) == name).Value = value;
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
        }
    }
}
