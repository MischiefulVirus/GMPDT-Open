// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionPsdFileRoutingTests
{
    [AvaloniaFact]
    public async Task Common_Open_Router_Uses_A_Real_Native_Tab_And_Leaves_Ordinary_Psd_On_Its_Old_Route()
    {
        using var files = new Fixture();
        using var ui = new IntakeWindow();
        var main = ui.Window;
        var ordinary = main.FindControl<DocumentView>("View")!.Document;
        var original = File.ReadAllBytes(files.Precise);
        using var readOnly = File.Open(files.Precise, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.True(DocumentIo.IsPrecisionPath(files.Precise));
        Assert.Contains("will not convert", Assert.Throws<NotSupportedException>(() => DocumentIo.Open(files.Precise)).Message);

        Assert.False(await main.TryOpenPrecisionPathAsync(files.Ordinary));
        Assert.Same(ordinary, main.FindControl<DocumentView>("View")!.Document);
        using (var importedOrdinary = DocumentIo.Open(files.Ordinary))
            Assert.Equal(0x123456, importedOrdinary.Active.Bmp.GetPixel(0, 0).ToArgb() & 0xFFFFFF);

        Assert.True(await main.TryOpenPrecisionPathAsync(files.Precise));
        var pane = VerifyNativePane(main);
        Assert.False(pane.HasUnsavedChanges);
        string exported = Path.Combine(files.Folder, "native-copy.png");
        pane.CurrentProject!.Composite().SaveNewFile(exported);
        Assert.Equal(((ushort)0x1235, (ushort)0xABCE, (ushort)0xFEDC, (ushort)65535), HighDepthPng.Load(exported).Pixel(1, 0));
        Assert.Equal(original, File.ReadAllBytes(files.Precise));
    }

    [AvaloniaFact]
    public async Task File_Open_Routes_PackBits_16_Bit_Psd_To_An_Editable_Precision_Tab()
    {
        using var files = new Fixture();
        using var ui = new IntakeWindow();
        string path = Path.Combine(files.Folder, "RLE exact RGB.psd");
        Fixture.Write(path, 16, Array.Empty<byte>(), packBits: true);
        byte[] original = File.ReadAllBytes(path);

        Assert.True(await ui.Window.TryOpenPrecisionPathAsync(path));
        var pane = VerifyNativePane(ui.Window);
        string exported = Path.Combine(files.Folder, "rle-export.png");
        pane.CurrentProject!.Composite().SaveNewFile(exported);
        Assert.Equal(((ushort)0x1235, (ushort)0xABCE, (ushort)0xFEDC, ushort.MaxValue),
            HighDepthPng.Load(exported).Pixel(1, 0));
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [AvaloniaFact]
    public async Task Unsupported_Psd_Stays_On_Precision_Error_Path_And_Does_Not_Block_Later_Startup_File()
    {
        using var files = new Fixture();
        using var ui = new IntakeWindow();
        var main = ui.Window;
        var ordinary = main.FindControl<DocumentView>("View")!.Document;
        Assert.True(DocumentIo.IsPrecisionPath(files.Unsupported));
        var error = await Assert.ThrowsAsync<NotSupportedException>(() => main.TryOpenPrecisionPathAsync(files.Unsupported));
        Assert.Contains("layer or mask", error.Message);
        string psb = Path.Combine(files.Folder, "Large document.psb");
        byte[] psbHeader = File.ReadAllBytes(files.Precise);
        BinaryPrimitives.WriteUInt16BigEndian(psbHeader.AsSpan(4, 2), 2);
        File.WriteAllBytes(psb, psbHeader);
        Assert.True(DocumentIo.IsPrecisionPath(psb));
        Assert.Contains("16-bit PSB is not supported", (await Assert.ThrowsAsync<NotSupportedException>(
            () => main.TryOpenPrecisionPathAsync(psb))).Message);
        Assert.Same(ordinary, main.FindControl<DocumentView>("View")!.Document);
        Assert.False(Host(main).IsVisible);
        await main.IntakeStartupFilesAsync(new[] { files.Unsupported, files.Precise });
        VerifyNativePane(main);
        Assert.Empty(main.OwnedWindows);
    }

    [AvaloniaFact]
    public async Task Typed_Local_Psd_Drops_Reject_Unsupported_Depth_Layers_And_Never_Use_An_8_Bit_Destination()
    {
        using var files = new Fixture();
        using var ui = new IntakeWindow();
        var main = ui.Window;
        var ordinary = main.FindControl<DocumentView>("View")!.Document;
        int prompts = 0, history = ordinary.HI;
        main.DropDestinationOverride = _ =>
        {
            prompts++;
            return Task.FromResult(MainWindow.FileDropNewLayer);
        };
        var status = main.FindControl<TextBlock>("StatusLeft")!;

        using (var unsupported = await main.StorageProvider.TryGetFileFromPathAsync(files.Unsupported))
        {
            Assert.NotNull(unsupported);
            Drop(main, unsupported);
            PumpUntil(() => status.Text?.Contains("layer or mask", StringComparison.Ordinal) == true);
        }
        Assert.Same(ordinary, main.FindControl<DocumentView>("View")!.Document);
        Assert.False(Host(main).IsVisible);
        Assert.False(main.HasPlacement);
        Assert.Equal(0, prompts);
        Assert.Equal(history, ordinary.HI);

        using (var supported = await main.StorageProvider.TryGetFileFromPathAsync(files.Precise))
        {
            Assert.NotNull(supported);
            Drop(main, supported);
            PumpUntil(() => Host(main).IsVisible);
        }
        VerifyNativePane(main);
        Assert.False(main.HasPlacement);
        Assert.Equal(0, prompts);
        Assert.Equal(history, ordinary.HI);
    }

    private static ContentControl Host(MainWindow main) => main.FindControl<ContentControl>("PrecisionTabHost")!;

    private static HighDepthPngPane VerifyNativePane(MainWindow main)
    {
        Assert.True(Host(main).IsVisible);
        Assert.Null(main.FindControl<DocumentView>("View")!.Document);
        var pane = Assert.IsType<HighDepthPngPane>(Host(main).Content);
        var project = Assert.IsType<HighDepthProject>(pane.CurrentProject);
        Assert.Equal(1, project.Count);
        Assert.Equal((2, 1), (project.Width, project.Height));
        Assert.Equal((ushort)0x1234, project[0].Image.Pixel(0, 0).R);
        pane.InspectPixel(1, 0);
        Assert.Equal("(1, 0)    R 4661    G 43982    B 65244    A 65535", pane.InspectedValues);
        return pane;
    }

    private static void Drop(MainWindow main, IStorageFile file)
    {
        Dispatcher.UIThread.RunJobs();
        using (main.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
        var surface = main.FindControl<DocumentView>("View")!;
        var point = surface.TranslatePoint(new Point(surface.Bounds.Width / 2, surface.Bounds.Height / 2), main)!.Value;
        var transfer = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(DataFormat.File, () => file);
        transfer.Add(item);
        main.DragDrop(point, RawDragEventType.DragEnter, transfer, DragDropEffects.Copy);
        main.DragDrop(point, RawDragEventType.Drop, transfer, DragDropEffects.Copy);
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Assert.True(ready(), "The PSD file drop did not finish.");
    }

    private sealed class IntakeWindow : IDisposable
    {
        internal MainWindow Window { get; } = new();

        internal IntakeWindow()
        {
            Window.EnableLocalFileDrop();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var owned in Window.OwnedWindows.ToArray()) owned.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal string Folder { get; } = Directory.CreateTempSubdirectory("gmpdt-psd16-routing-").FullName;
        internal string Precise { get; }
        internal string Ordinary { get; }
        internal string Unsupported { get; }

        internal Fixture()
        {
            Precise = Path.Combine(Folder, "Exact RGB.PSD");
            Ordinary = Path.Combine(Folder, "Ordinary RGB.psd");
            Unsupported = Path.Combine(Folder, "Layered RGB.psd");
            Write(Precise, 16, Array.Empty<byte>());
            Write(Ordinary, 8, Array.Empty<byte>());
            Write(Unsupported, 16, new byte[8]);
        }

        internal static void Write(string path, ushort depth, byte[] layerData, bool packBits = false)
        {
            using var output = File.Create(path);
            output.Write("8BPS"u8);
            Write16(1);
            output.Write(new byte[6]);
            Write16(3);
            Write32(1);
            Write32(2);
            Write16(depth);
            Write16(3);
            Write32(0);
            Write32(0);
            Write32((uint)layerData.Length);
            output.Write(layerData);
            Write16((ushort)(packBits ? 1 : 0));
            if (packBits)
            {
                foreach (var _ in new[] { 0, 1, 2 }) Write16(5);
                foreach (ushort first in new ushort[] { 0x1234, 0xABCD, 0xFEDB })
                {
                    output.WriteByte(3); // Four literal bytes for two RGB16 samples.
                    Write16(first);
                    Write16((ushort)(first + 1));
                }
            }
            else if (depth == 8) output.Write(new byte[] { 0x12, 0x13, 0x34, 0x35, 0x56, 0x57 });
            else
                foreach (ushort value in new ushort[] { 0x1234, 0x1235, 0xABCD, 0xABCE, 0xFEDB, 0xFEDC })
                    Write16(value);

            void Write16(ushort value)
            {
                Span<byte> bytes = stackalloc byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
                output.Write(bytes);
            }

            void Write32(uint value)
            {
                Span<byte> bytes = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                output.Write(bytes);
            }
        }

        public void Dispose() => Directory.Delete(Folder, recursive: true);
    }
}
