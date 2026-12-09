// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

/// <summary>Writes a flattened, profiled, classic Photoshop CMYK raster. No editable layers or alpha channel are written.</summary>
internal static class CmykPsdExport
{
    internal const int MaxSide = 30000;
    internal const long MaxPixels = 64L * 1024 * 1024;

    internal static void Save(SD.Bitmap source, CmykPrintProfile profile, string path)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(profile);
        ValidateSize(source.Width, source.Height);
        string output = Path.GetFullPath(path);
        string staging = Path.Combine(Path.GetDirectoryName(output), ".gmpdt-print-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            CmykSoftProof.WithPrintConverter(profile, convert =>
            {
                using var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
                Write(stream, source, profile, convert);
                stream.Flush(flushToDisk: true);
            });
            File.Move(staging, output, overwrite: true);
        }
        finally
        {
            try { File.Delete(staging); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static void ValidateSize(int width, int height)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide || (long)width * height > MaxPixels)
            throw new InvalidDataException("Flattened CMYK PSD export is limited to 30,000 pixels per side and 64 million pixels total.");
    }

    internal static unsafe void Write(Stream output, SD.Bitmap source, CmykPrintProfile profile, CmykSoftProof.PrintRow convert)
    {
        int width = source.Width, height = source.Height;
        ValidateSize(width, height);

        output.Write("8BPS"u8);
        U16(output, 1); // Classic PSD.
        output.Write(new byte[6]);
        U16(output, 4); // CMYK, no alpha.
        U32(output, (uint)height);
        U32(output, (uint)width);
        U16(output, 8);
        U16(output, 4); // CMYK color mode.
        U32(output, 0); // No color-mode-specific data.

        int iccPadding = profile.Data.Length % 2;
        // Both resources have a 12-byte header with an empty (padded) Pascal name.
        const int resolutionLength = 16;
        U32(output, (uint)(12 + resolutionLength + 12 + profile.Data.Length + iccPadding));
        Resource(output, 1005, resolutionLength);
        U32(output, FixedResolution(source.HorizontalResolution));
        U16(output, 1); // pixels per inch
        U16(output, 1); // width measured in inches
        U32(output, FixedResolution(source.VerticalResolution));
        U16(output, 1);
        U16(output, 1);
        Resource(output, 1039, (uint)profile.Data.Length);
        output.Write(profile.Data);
        if (iccPadding != 0) output.WriteByte(0);

        U32(output, 0); // No layer and mask section.
        U16(output, 0); // Uncompressed planar image data.
        long start = output.Position, planeLength = (long)width * height;
        output.SetLength(start + planeLength * 4);
        byte[] rgb = new byte[width * 3], cmyk = new byte[width * 4], channel = new byte[width];
        var pixels = source.LockBits(new SD.Rectangle(0, 0, width, height), SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                var row = (byte*)pixels.Scan0 + (nint)y * pixels.Stride;
                for (int x = 0; x < width; x++)
                {
                    var p = row + x * 4;
                    int alpha = p[3], destination = x * 3;
                    rgb[destination] = OverWhite(p[2], alpha);
                    rgb[destination + 1] = OverWhite(p[1], alpha);
                    rgb[destination + 2] = OverWhite(p[0], alpha);
                }
                convert(rgb, cmyk);
                for (int c = 0; c < 4; c++)
                {
                    // Photoshop stores inverted CMYK ink values (255 is no ink).
                    for (int x = 0; x < width; x++) channel[x] = (byte)(255 - cmyk[x * 4 + c]);
                    output.Position = start + c * planeLength + (long)y * width;
                    output.Write(channel);
                }
            }
        }
        finally { source.UnlockBits(pixels); }
    }

    private static byte OverWhite(int value, int alpha) =>
        (byte)((value * alpha + 255 * (255 - alpha) + 127) / 255);

    private static uint FixedResolution(float value) =>
        (uint)(Math.Clamp(float.IsFinite(value) && value > 0 ? (double)value : 96d, 1d, 65000d) * 65536d + .5);

    private static void Resource(Stream s, ushort id, uint length)
    {
        s.Write("8BIM"u8);
        U16(s, id);
        U16(s, 0); // Empty, even-padded Pascal name.
        U32(s, length);
    }

    private static void U16(Stream s, ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
        s.Write(bytes);
    }

    private static void U32(Stream s, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        s.Write(bytes);
    }
}
