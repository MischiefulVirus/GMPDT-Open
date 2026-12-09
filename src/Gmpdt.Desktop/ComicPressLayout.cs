// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using SD = System.Drawing;

namespace PaintClone;

internal enum ComicPressRegion { Canvas, Trim, Safe }

internal sealed record ComicPressLayout(int Width, int Height, int Bleed, int SafeInset, int Dpi, int Spine = 0)
{
    private static readonly ConditionalWeakTable<Document, ComicPressLayout> assigned = new();

    internal bool IsCover => Spine > 0;
    internal int FaceWidth => IsCover ? (Width - 2 * Bleed - Spine) / 2 : Width - 2 * Bleed;

    internal static ComicPressLayout Cover(int faceWidth, int faceHeight, int spine, int bleed, int safe, int dpi)
    {
        if (faceWidth < 64 || faceHeight < 64 || spine < 1 || bleed < 0 || safe < 0)
            throw new ArgumentException("Cover faces, spine and margins must have valid pixel dimensions.");
        var layout = new ComicPressLayout(checked(2 * faceWidth + spine + 2 * bleed),
            checked(faceHeight + 2 * bleed), bleed, safe, dpi, spine);
        if (!layout.IsValid()) throw new ArgumentException("The cover is too large or its margins leave no safe area.");
        return layout;
    }

    internal bool IsValid() => Width is >= 1 and <= 16384 && Height is >= 1 and <= 16384 &&
        (long)Width * Height <= 32_000_000 && Bleed is >= 0 and <= 4096 && SafeInset is >= 0 and <= 4096 &&
        Dpi is >= 36 and <= 2400 && Spine is >= 0 and <= 4096 && FaceWidth > 2 * SafeInset &&
        Height - 2 * Bleed > 2 * SafeInset && (Spine == 0 || (Width - 2 * Bleed - Spine) % 2 == 0);

    internal static ComicPressLayout Find(Document document) =>
        assigned.TryGetValue(document, out var layout) && layout.Width == document.W && layout.Height == document.H
            ? layout : null;

    internal static void Set(Document document, ComicPressLayout layout)
    {
        if (!layout.IsValid() || document.W != layout.Width || document.H != layout.Height)
            throw new InvalidDataException("The print layout does not match the canvas.");
        assigned.Remove(document);
        assigned.Add(document, layout);
    }

    internal static ComicPressLayout FromCanvas(Document document)
    {
        if (Find(document) is { } stored) return stored;
        int side = Math.Min(document.W, document.H);
        int bleed = (int)(side * .025);
        return new ComicPressLayout(document.W, document.H, bleed, (int)(side * .0375), 300);
    }

    internal SD.Rectangle Bounds(ComicPressRegion region)
    {
        if (!IsValid()) throw new InvalidDataException("The print layout is outside the supported dimensions.");
        int inset = region switch
        {
            ComicPressRegion.Canvas => 0,
            ComicPressRegion.Trim => Bleed,
            ComicPressRegion.Safe => Bleed + SafeInset,
            _ => throw new ArgumentOutOfRangeException(nameof(region)),
        };
        return new SD.Rectangle(inset, inset, Width - inset * 2, Height - inset * 2);
    }

    internal SD.Bitmap Render(Document document, ComicPressRegion region)
    {
        if (document.W != Width || document.H != Height)
            throw new InvalidOperationException("The canvas changed size. Reopen the export dialog.");
        var bounds = Bounds(region);
        var source = document.CopyExportComposite();
        if (bounds.Size == source.Size) return source;
        using (source)
        {
            var target = Px.Make(bounds.Width, bounds.Height);
            try
            {
                using var graphics = SD.Graphics.FromImage(target);
                graphics.CompositingMode = SD.Drawing2D.CompositingMode.SourceCopy;
                graphics.InterpolationMode = SD.Drawing2D.InterpolationMode.NearestNeighbor;
                graphics.DrawImage(source, new SD.Rectangle(0, 0, bounds.Width, bounds.Height), bounds.X, bounds.Y,
                    bounds.Width, bounds.Height, SD.GraphicsUnit.Pixel);
                return target;
            }
            catch { target.Dispose(); throw; }
        }
    }

    internal static void WritePrintPng(SD.Bitmap rendered, int dpi, string path)
    {
        if (dpi is < 36 or > 2400) throw new ArgumentOutOfRangeException(nameof(dpi));
        var target = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(target)!;
        var token = Guid.NewGuid().ToString("N");
        var original = Path.Combine(directory, ".gmpdt-print-raster-" + token + ".tmp");
        var staging = Path.Combine(directory, ".gmpdt-print-" + token + ".tmp");
        try
        {
            using (var stream = new FileStream(original, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                rendered.Save(stream, SD.Imaging.ImageFormat.Png);
            using (var input = File.OpenRead(original))
            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                WritePngDensity(input, output, dpi);
            File.Move(staging, target, overwrite: true);
        }
        finally { File.Delete(original); File.Delete(staging); }
    }

    // The portable raster encoder does not embed the workspace DPI. Add pHYs
    // after IHDR, keeping all compressed image and ancillary bytes unchanged.
    internal static void WritePngDensity(Stream input, Stream output, int dpi)
    {
        Span<byte> initial = stackalloc byte[33];
        input.ReadExactly(initial);
        if (!initial[..8].SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(initial[8..12]) != 13 ||
            !initial[12..16].SequenceEqual("IHDR"u8))
            throw new InvalidDataException("Expected a rendered PNG.");
        output.Write(initial);
        Span<byte> density = stackalloc byte[21];
        BinaryPrimitives.WriteUInt32BigEndian(density, 9);
        "pHYs"u8.CopyTo(density[4..]);
        uint ppm = (uint)Math.Round(dpi / .0254);
        BinaryPrimitives.WriteUInt32BigEndian(density[8..], ppm);
        BinaryPrimitives.WriteUInt32BigEndian(density[12..], ppm);
        density[16] = 1;
        uint crc = 0xffffffff;
        foreach (byte value in density[4..17])
        {
            crc ^= value;
            for (int n = 0; n < 8; n++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        }
        BinaryPrimitives.WriteUInt32BigEndian(density[17..], ~crc);
        output.Write(density);

        Span<byte> header = stackalloc byte[8];
        var buffer = new byte[64 * 1024];
        while (input.Position < input.Length)
        {
            input.ReadExactly(header);
            long bytes = BinaryPrimitives.ReadUInt32BigEndian(header[..4]) + 4L;
            if (bytes > input.Length - input.Position) throw new InvalidDataException("The rendered PNG is incomplete.");
            if (header[4..].SequenceEqual("pHYs"u8))
            {
                input.Position += bytes;
                continue;
            }
            output.Write(header);
            while (bytes > 0)
            {
                int count = (int)Math.Min(bytes, buffer.Length);
                input.ReadExactly(buffer.AsSpan(0, count));
                output.Write(buffer, 0, count);
                bytes -= count;
            }
        }
    }
}
