// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayeredPsdTests
{
    // Synthetic colors only, emitted by ImageMagick 7's PSD writer through Magick.NET 15.1.1:
    // 5x4 blue Paper, 2x2 green Ink at (+2,+1), RLE on each channel.
    private const string IndependentRlePsd =
        "OEJQUwABAAAAAAAAAAMAAAAEAAAABQAIAAMAAAAAAAAAAAAAAPoAAADyAAIAAAAAAAAAAAAAAAQAAAAFAAMAAAAAABYAAQAAABYAAgAAABY4QklNbXJvbv8AAQAAAAAQAAAAAAAAAAAFUGFwZXIAAAAAAAEAAAACAAAAAwAAAAQAAwAAAAAADgABAAAADgACAAAADjhCSU1tcm9u/wABAAAAAAwAAAAAAAAAAANJbmsAAQADAAMAAwAD/CKA/CKA/CKA/CKAAAEAAwADAAMAA/xEgPxEgPxEgPxEgAABAAMAAwADAAP83YD83YD83YD83YAAAQAEAAQBFhaAARYWgAABAAQABAHMzIABzMyAAAEABAAEAUREgAFERIAAAAAAAAEAAwAIAAgAAwADAAgACAADAAMACAAIAAP8IoABIiICFhYigAEiIgIWFiKA/CKA/ESAAUREAszMRIABREQCzMxEgPxEgPzdgAHd3QJERN2AAd3dAkRE3YD83YA=";

    [AvaloniaFact]
    public async Task StartupOpensIndependentRleFileAsLayersAndAutomationSavesWithoutFlattening()
    {
        using var dir = new Scratch();
        string source = dir.At("external RLE.psd");
        string destination = dir.At("from editor.psd");
        byte[] original = Convert.FromBase64String(IndependentRlePsd);
        File.WriteAllBytes(source, original);
        Assert.True(DocumentIo.CanOpen(source));
        Assert.True(DocumentIo.CanSave(".psd"));
        Assert.Contains("*.psd", DocumentIo.OpenPatterns.Split(';'));
        Assert.Contains("*.psd", DocumentIo.SavePatterns.Split(';'));

        var window = new MainWindow();
        window.Show();
        try
        {
            await window.IntakeStartupFilesAsync(new[] { source });
            var doc = window.FindControl<DocumentView>("View")!.Document;
            Assert.Equal((5, 4), (doc.W, doc.H));
            Assert.Equal(new[] { "Paper", "Ink" }, doc.Layers.Select(layer => layer.Name));
            Assert.Null(doc.FilePath); // Do not overwrite an imported original on a plain Save.
            Assert.False(doc.Dirty);
            Assert.Equal(0xff2244ddu, (uint)doc.Layers[0].Bmp.GetPixel(0, 0).ToArgb());
            Assert.Equal(0xff16cc44u, (uint)doc.Active.Bmp.GetPixel(2, 1).ToArgb());
            Assert.Equal(0, doc.Active.Bmp.GetPixel(1, 1).A);
            Assert.Equal(0xff16cc44u, (uint)doc.Composite().GetPixel(2, 1).ToArgb());

            var saved = JsonSerializer.SerializeToElement(window.ExecuteAutomation("save_as",
                JsonSerializer.SerializeToElement(new { path = destination })));
            Assert.False(saved.GetProperty("exported").GetBoolean());
            Assert.Equal(original, File.ReadAllBytes(source));
            using var reopened = DocumentIo.Open(destination);
            Assert.Equal(new[] { "Paper", "Ink" }, reopened.Layers.Select(layer => layer.Name));
            Assert.Equal(Px.Get(doc.Composite()), Px.Get(reopened.Composite()));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void PsdRoundTripPreservesPositionsUnicodeNamesLayerOpacityMasksAndFolders()
    {
        using var dir = new Scratch();
        using var doc = new Document(7, 5);
        var folder = new LayerSettings(FolderId: "group", FolderName: "Manga 漫画");
        var paper = new Layer(7, 5, "Paper");
        using (var g = SD.Graphics.FromImage(paper.Bmp)) g.Clear(SD.Color.White);
        doc.Layers.Add(paper);
        var lines = new Layer(7, 5, "Inks 線 ✶")
        {
            Settings = folder with { AlphaLock = true },
            Blend = BlendMode.Multiply, Opacity = 128f / 255f,
            RasterMask = Enumerable.Repeat((byte)255, 35).ToArray(),
        };
        lines.Bmp.SetPixel(3, 2, SD.Color.FromArgb(213, 10, 89, 206));
        lines.Bmp.SetPixel(4, 3, SD.Color.Red);
        lines.RasterMask[2 * 7 + 3] = 0;
        lines.RasterMask[3 * 7 + 4] = 112;
        doc.Layers.Add(lines);
        var glaze = new Layer(7, 5, "Glaze")
        {
            Visible = false, Settings = folder with { Clipped = true },
            RasterMaskEnabled = false, RasterMask = new byte[35],
        };
        glaze.Bmp.SetPixel(3, 1, SD.Color.SkyBlue);
        doc.Layers.Add(glaze);
        doc.Cur = 2;
        doc.Commit("Fixture");
        string path = dir.At("layers.psd");
        DocumentIo.Save(doc, path);
        Assert.False(doc.Dirty);
        using var reopened = DocumentIo.Open(path);
        Assert.Equal(new[] { "Paper", "Inks 線 ✶", "Glaze" }, reopened.Layers.Select(layer => layer.Name));
        Assert.Null(reopened.Layers[0].Settings.FolderId);
        Assert.NotNull(reopened.Layers[1].Settings.FolderId);
        Assert.Equal("Manga 漫画", reopened.Layers[1].Settings.FolderName);
        Assert.Equal(reopened.Layers[1].Settings.FolderId, reopened.Layers[2].Settings.FolderId);
        Assert.True(reopened.Layers[1].Settings.AlphaLock);
        Assert.True(reopened.Layers[2].Settings.Clipped);
        Assert.False(reopened.Layers[2].Visible);
        Assert.Equal(128f / 255f, reopened.Layers[1].Opacity);
        Assert.Equal(BlendMode.Multiply, reopened.Layers[1].Blend);
        Assert.Equal(Px.Get(lines.Bmp), Px.Get(reopened.Layers[1].Bmp));
        Assert.Equal(Px.Get(glaze.Bmp), Px.Get(reopened.Layers[2].Bmp));
        Assert.Equal(lines.RasterMask, reopened.Layers[1].RasterMask);
        Assert.Equal(glaze.RasterMask, reopened.Layers[2].RasterMask);
        Assert.True(reopened.Layers[1].RasterMaskEnabled);
        Assert.False(reopened.Layers[2].RasterMaskEnabled);
        Assert.Equal(Px.Get(doc.Composite()), Px.Get(reopened.Composite()));
    }

    [AvaloniaFact]
    public void MergedAlphaUsesPhotoshopWhiteMatteButEditableLayerKeepsStraightColors()
    {
        using var dir = new Scratch();
        using var doc = new Document(1, 1, false);
        var original = SD.Color.FromArgb(128, 80, 110, 150);
        doc.Active.Bmp.SetPixel(0, 0, original);
        doc.Commit("Alpha fixture");
        string path = dir.At("alpha.psd");
        DocumentIo.Save(doc, path);
        Assert.Equal(new byte[] { 167, 182, 202, 128 }, File.ReadAllBytes(path)[^4..]);
        using var roundTrip = DocumentIo.Open(path);
        Assert.Equal(original.ToArgb(), roundTrip.Active.Bmp.GetPixel(0, 0).ToArgb());
    }

    [AvaloniaFact]
    public void UnsupportedLiveFeaturesCannotOverwriteAnExistingFileOrChangeTheDocument()
    {
        using var dir = new Scratch();
        using var doc = new Document(4, 3, false);
        doc.Active.Settings = doc.Active.Settings with
        {
            LayerEffect = new LiveAdjustment("Invert Colors", Array.Empty<double>()),
        };
        doc.Commit("Effect", false);
        string path = dir.At("existing.psd");
        byte[] sentinel = { 17, 26, 55, 128 };
        File.WriteAllBytes(path, sentinel);
        string before = doc.Name;
        Assert.Throws<NotSupportedException>(() => DocumentIo.Save(doc, path));
        Assert.Equal(sentinel, File.ReadAllBytes(path));
        Assert.Equal(before, doc.Name);
        Assert.Null(doc.FilePath);
        Assert.True(doc.Dirty);
    }

    [Fact]
    public void TruncationAndUnreasonableDimensionsAreRejected()
    {
        using var dir = new Scratch();
        string path = dir.At("bad.psd");
        byte[] input = Convert.FromBase64String(IndependentRlePsd);
        File.WriteAllBytes(path, input[..100]);
        Assert.Throws<InvalidDataException>(() => DocumentIo.Open(path));
        Array.Fill(input, (byte)255, 14, 4); // uint32 height
        File.WriteAllBytes(path, input);
        Assert.Throws<NotSupportedException>(() => DocumentIo.Open(path));
    }

    private sealed class Scratch : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("gmpdt-psd-").FullName;
        internal string At(string name) => Path.Combine(root, name);
        public void Dispose() => Directory.Delete(root, recursive: true);
    }
}
