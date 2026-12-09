// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// Parity checks for the Studio paper preview, QR placement and CMYK TIFF export against
/// the WinForms reference in <c>StudioProjects.cs</c> and <c>CmykTiff.cs</c>.
/// </summary>
public class PrintAndQrParityTests
{
    // ---------------------------------------------------------------- QR dialog contract

    [AvaloniaFact]
    public void QrDialog_Uses_Original_Text_Limit_And_Module_Size_Box()
    {
        using var session = new Session();
        var task = session.Window.ShowPlaceQrCodeDialogAsync();
        var dialog = PumpForDialog(session.Window, "QR code");

        var text = Text(dialog, "Text or URL");
        Assert.Equal(1000, text.MaxLength);
        Assert.Equal(MainWindow.QrMaximumTextLength, text.MaxLength);

        var module = Number(dialog, "Module size");
        Assert.Equal(6m, module.Value ?? -1m);
        Assert.Equal((decimal)MainWindow.QrDefaultModuleSize, module.Value ?? -1m);
        Assert.Equal((decimal)MainWindow.QrMinimumModuleSize, module.Minimum);
        Assert.Equal((decimal)MainWindow.QrMaximumModuleSize, module.Maximum);

        Click(dialog, "Cancel");
        PumpUntil(() => task.IsCompleted, "QR dialog should close");
        Assert.False(session.Window.HasPlacement);
    }

    [AvaloniaFact]
    public void QrDialog_Empty_Text_Places_Nothing()
    {
        using var session = new Session();
        var document = session.Document;
        int history = document.HI;

        var task = session.Window.ShowPlaceQrCodeDialogAsync();
        var dialog = PumpForDialog(session.Window, "QR code");
        Click(dialog, "OK"); // text left empty
        PumpUntil(() => task.IsCompleted, "empty QR text should return without placing");

        Assert.False(session.Window.HasPlacement);
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
    }

    [AvaloniaFact]
    public async Task QrPlacement_Is_A_Pending_Lossless_New_Layer_That_Undoes_Once()
    {
        using var session = new Session(width: 400, height: 400);
        var window = session.Window;
        var document = session.Document;
        Fill(document, unchecked((int)0xFFFFFFFF));
        int history = document.HI;

        Assert.True(await window.PlaceQrCodeAsync("https://example.com", 6));
        Assert.True(window.HasPlacement);
        // The generated raster is only a draft until the user confirms the placement.
        Assert.Equal(history, document.HI);
        Assert.Equal(1, document.Layers.Count);

        var expected = MainWindow.CreateQrBitmap("https://example.com", 6);
        try
        {
            // A real QR raster: square, whole modules, a white quiet zone and both inks.
            Assert.Equal(expected.Width, expected.Height);
            Assert.Equal(0, expected.Width % 6);
            Assert.Equal(unchecked((int)0xFFFFFFFF), expected.GetPixel(0, 0).ToArgb());
            var generated = Px.Get(expected);
            Assert.Contains(generated, pixel => (pixel & 0xFF) == 0);
            Assert.Contains(generated, pixel => (pixel & 0xFF) == 255);

            var bounds = window.PlacementBounds;
            Assert.Equal(expected.Width, (int)Math.Round(bounds.Width));
            Assert.Equal(expected.Height, (int)Math.Round(bounds.Height));

            ClickNamed(window, "FinishEditAction"); // user confirmation
            Assert.False(window.HasPlacement);
            Assert.Equal(history + 1, document.HI);
            Assert.Equal("Place QR Code", document.Hist[document.HI].Name);
            Assert.Equal(2, document.Layers.Count);

            // Native-size nearest-neighbor placement keeps the raster byte-for-byte in the
            // top-left region; the committed layer itself is canvas-sized.
            var qr = Px.Get(expected);
            var canvas = Px.Get(document.Active.Bmp);
            var placed = new int[qr.Length];
            for (int y = 0; y < expected.Height; y++)
                Array.Copy(canvas, y * document.W, placed, y * expected.Width, expected.Width);
            Assert.Equal(qr, placed);

            document.Undo();
            Assert.Equal(history, document.HI);
            Assert.Single(document.Layers);
            Assert.All(Px.Get(document.Active.Bmp),
                pixel => Assert.Equal(unchecked((int)0xFFFFFFFF), pixel));
        }
        finally { expected.Dispose(); }
    }

    [AvaloniaFact]
    public async Task QrPlacement_Rejects_Out_Of_Range_Input()
    {
        using var session = new Session(width: 400, height: 400);
        var document = session.Document;
        int history = document.HI;

        Assert.False(await session.Window.PlaceQrCodeAsync("", 6));
        Assert.False(await session.Window.PlaceQrCodeAsync("hello", 0));
        Assert.False(await session.Window.PlaceQrCodeAsync("hello", 21));
        Assert.False(await session.Window.PlaceQrCodeAsync(new string('x', 1001), 6));

        Assert.False(session.Window.HasPlacement);
        Assert.Equal(history, document.HI);
    }

    // ---------------------------------------------------------------- paper preview

    [AvaloniaFact]
    public void Paper_Texture_Is_The_Original_Deterministic_88px_Grain()
    {
        var actual = MainWindow.BuildPaperPixels();
        Assert.Equal(MainWindow.PaperTextureSize * MainWindow.PaperTextureSize, actual.Length);

        var random = new Random(375);
        var expected = new int[MainWindow.PaperTextureSize * MainWindow.PaperTextureSize];
        for (int i = 0; i < expected.Length; i++)
            expected[i] = random.Next(2) == 0
                ? (random.Next(0, 26) << 24)
                : (random.Next(0, 23) << 24) | 0xfff7df;
        Assert.Equal(expected, actual);

        using var texture = MainWindow.CreatePaperTexture();
        Assert.Equal(MainWindow.PaperTextureSize, texture.PixelSize.Width);
        Assert.Equal(MainWindow.PaperTextureSize, texture.PixelSize.Height);
    }

    [AvaloniaFact]
    public void Paper_Toggle_Is_Independent_And_Does_Not_Touch_Documents()
    {
        using var session = new Session();
        var window = session.Window;
        var document = session.Document;
        int history = document.HI;
        bool guides = window.ManuscriptGuidesEnabled;

        Assert.False(window.PaperPreviewEnabled);
        window.TogglePaperPreview();
        Assert.True(window.PaperPreviewEnabled);
        Assert.Equal(guides, window.ManuscriptGuidesEnabled); // comic guides are separate

        window.TogglePaperPreview();
        Assert.False(window.PaperPreviewEnabled);
        Assert.Equal(history, document.HI);
        Assert.False(document.Dirty);
    }

    // ---------------------------------------------------------------- CMYK TIFF

    [AvaloniaFact]
    public void CmykTiffWriter_Writes_Exact_Cmyk_Tags_And_Pixels()
    {
        string path = Path.Combine(Path.GetTempPath(), "gmpdt-cmyk-" + Guid.NewGuid().ToString("N") + ".tif");
        try
        {
            using (var bitmap = Px.Make(2, 1))
            {
                Px.Set(bitmap, new[] { unchecked((int)0xFFFF0000), unchecked((int)0xFFFFFFFF) });
                MainWindow.CmykTiffWriter.Save(path, bitmap);
            }

            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal((byte)'I', bytes[0]);
            Assert.Equal((byte)'I', bytes[1]);
            Assert.Equal((ushort)42, BitConverter.ToUInt16(bytes, 2));
            int ifd = BitConverter.ToInt32(bytes, 4);
            Assert.Equal(8, ifd);
            int count = BitConverter.ToUInt16(bytes, ifd);
            Assert.Equal(15, count);

            var tags = ReadTags(bytes);
            Assert.Equal(4, tags[256].Type);
            Assert.Equal(2, tags[256].Value);   // width
            Assert.Equal(1, tags[257].Value);   // height
            Assert.Equal(5, tags[262].Value);   // photometric = CMYK
            Assert.Equal(1, tags[259].Value);   // no compression
            Assert.Equal(4, tags[277].Value);   // samples per pixel
            Assert.Equal(8, tags[279].Value);   // strip byte count = 2 * 1 * 4
            Assert.Equal(2, tags[296].Value);   // resolution unit = inch
            Assert.Equal(1, tags[332].Value);   // sample format = unsigned
            Assert.Equal(4, tags[334].Value);   // ink set tag, as written by the shared code

            int bits = tags[258].Value;
            Assert.Equal(new ushort[] { 8, 8, 8, 8 }, new[]
            {
                BitConverter.ToUInt16(bytes, bits),
                BitConverter.ToUInt16(bytes, bits + 2),
                BitConverter.ToUInt16(bytes, bits + 4),
                BitConverter.ToUInt16(bytes, bits + 6),
            });

            int resolution = tags[282].Value;
            Assert.Equal(96, BitConverter.ToInt32(bytes, resolution));
            Assert.Equal(1, BitConverter.ToInt32(bytes, resolution + 4));

            // Opaque red -> C0 M255 Y255 K0; opaque white -> all zero.
            int pixels = tags[273].Value;
            Assert.Equal(new byte[] { 0, 255, 255, 0, 0, 0, 0, 0 },
                bytes.Skip(pixels).Take(8).ToArray());
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [AvaloniaFact]
    public void ExportCmykToFile_Flattens_And_Replaces_Without_Leaving_Staging_Files()
    {
        string directory = Path.Combine(Path.GetTempPath(), "gmpdt-cmyk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "page.tif");
        try
        {
            using var session = new Session(width: 2, height: 1);
            var document = session.Document;
            Px.Set(document.Active.Bmp, new[]
            {
                unchecked((int)0xFF000000), // opaque black
                unchecked((int)0xFFFFFFFF), // opaque white
            });
            document.Commit("Fill");
            document.MarkSaved();

            File.WriteAllBytes(path, new byte[] { 9, 9, 9 }); // pre-existing destination
            MainWindow.ExportCmykToFile(document, path);

            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal((byte)'I', bytes[0]);
            Assert.NotEqual((byte)9, bytes[2]);
            var tags = ReadTags(bytes);
            int pixels = tags[273].Value;
            // black -> C0 M0 Y0 K255; white -> all zero.
            Assert.Equal(new byte[] { 0, 0, 0, 255, 0, 0, 0, 0 },
                bytes.Skip(pixels).Take(8).ToArray());
            Assert.Empty(Directory.GetFiles(directory, ".gmpdt-*.tmp"));
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (IOException) { }
        }
    }

    // ---------------------------------------------------------------- infrastructure

    private static Dictionary<int, (int Type, int Count, int Value)> ReadTags(byte[] bytes)
    {
        int ifd = BitConverter.ToInt32(bytes, 4);
        int count = BitConverter.ToUInt16(bytes, ifd);
        var tags = new Dictionary<int, (int, int, int)>();
        for (int i = 0; i < count; i++)
        {
            int at = ifd + 2 + i * 12;
            tags[BitConverter.ToUInt16(bytes, at)] = (
                BitConverter.ToUInt16(bytes, at + 2),
                BitConverter.ToInt32(bytes, at + 4),
                BitConverter.ToInt32(bytes, at + 8));
        }
        return tags;
    }

    private sealed class Session : IDisposable
    {
        internal MainWindow Window { get; }
        internal DocumentView View { get; }
        internal Document Document => View.Document;

        internal Session(int width = 8, int height = 8)
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
            View = Window.FindControl<DocumentView>("View")!;
            Execute(Window, "new_image", new { width, height, transparent = false });
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame().Dispose();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (!Window.IsVisible) return;
            int count = Execute(Window, "get_state").GetProperty("tabs").GetArrayLength();
            for (int index = count - 1; index >= 0; index--)
                Execute(Window, "close_tab", new { index, discard = true });
            Window.Close();
        }
    }

    private static void Fill(Document document, int argb)
    {
        var pixels = new int[document.W * document.H];
        Array.Fill(pixels, argb);
        Px.Set(document.Active.Bmp, pixels);
        document.Commit("Fill");
        document.MarkSaved();
    }

    private static NumericUpDown Number(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<NumericUpDown>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static TextBox Text(Window dialog, string name) =>
        dialog.GetVisualDescendants().OfType<TextBox>()
            .Single(control => AutomationProperties.GetName(control) == name);

    private static void Click(Window dialog, string label)
    {
        dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickNamed(MainWindow window, string name)
    {
        window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static Window PumpForDialog(MainWindow window, string title)
    {
        Window found = null;
        PumpUntil(() =>
        {
            found = window.OwnedWindows.FirstOrDefault(candidate => candidate.Title == title);
            return found != null;
        }, $"dialog '{title}' should open");
        return found;
    }

    private static void PumpUntil(Func<bool> condition, string message, int timeoutMilliseconds = 8000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.ElapsedMilliseconds < timeoutMilliseconds)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), message);
    }

    private static JsonElement Execute(MainWindow window, string command, object args = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));
}