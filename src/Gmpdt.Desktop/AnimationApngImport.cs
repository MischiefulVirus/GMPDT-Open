// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class AnimationTimeline
{
    private readonly record struct ApngControl(int W, int H, int X, int Y, int Delay, byte Dispose, byte Blend);

    /// <summary>Appends fully composed APNG frames without mutating the timeline on malformed input.</summary>
    public static int ImportApng(string path, AnimationTimeline timeline, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        using var input = File.OpenRead(path);
        if (input.Length > MaximumProjectBytes)
            throw new InvalidDataException("The APNG file is too large.");
        Span<byte> signature = stackalloc byte[8];
        input.ReadExactly(signature);
        if (!signature.SequenceEqual(PngSignature))
            throw new InvalidDataException("Choose a valid animated PNG.");

        var decoded = new List<Frame>();
        byte[] ihdr = null, palette = null, transparency = null;
        int width = 0, height = 0, expected = 0, sequence = 0;
        int[] canvas = null;
        bool sawIdat = false, sawEnd = false, usesIdat = false, hasPixels = false;
        ApngControl control = default;
        MemoryStream frame = null;

        try
        {
            Span<byte> chunkHeader = stackalloc byte[8];
            Span<byte> crc = stackalloc byte[4];
            while (input.Position < input.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                input.ReadExactly(chunkHeader);
                var type = chunkHeader[4..];
                int length = BinaryPrimitives.ReadInt32BigEndian(chunkHeader);
                if (length < 0 || length > MaximumCelBytes || length > input.Length - input.Position - 4)
                    throw new InvalidDataException("Invalid APNG chunk size.");
                if (ihdr == null && !type.SequenceEqual("IHDR"u8))
                    throw new InvalidDataException("The APNG has no PNG header.");
                if (type.SequenceEqual("IHDR"u8) || type.SequenceEqual("acTL"u8) || type.SequenceEqual("fcTL"u8) ||
                    type.SequenceEqual("PLTE"u8) || type.SequenceEqual("tRNS"u8) || type.SequenceEqual("IEND"u8))
                {
                    if (length > 768) throw new InvalidDataException("Invalid APNG metadata size.");
                }
                else if (!type.SequenceEqual("IDAT"u8) && !type.SequenceEqual("fdAT"u8))
                {
                    // Neither animation frames nor color-key transparency depend on these ancillary chunks.
                    if (type[0] is >= (byte)'A' and <= (byte)'Z')
                        throw new InvalidDataException("The APNG contains an unknown required PNG chunk.");
                    input.Position += length + 4L;
                    continue;
                }

                var data = new byte[length];
                input.ReadExactly(data);
                input.ReadExactly(crc);
                if (BinaryPrimitives.ReadUInt32BigEndian(crc) != PngChunkCrc(type, data))
                    throw new InvalidDataException("The APNG has a damaged PNG chunk.");

                if (type.SequenceEqual("IHDR"u8))
                {
                    if (ihdr != null || length != 13)
                        throw new InvalidDataException("Invalid APNG header.");
                    ihdr = data;
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4));
                    ValidateCanvas(width, height, timeline.Count + 1);
                    if (timeline.Count > 0 && timeline[0].Image.Size != new SD.Size(width, height))
                        throw new InvalidOperationException("All frames must have the same canvas size.");
                }
                else if (type.SequenceEqual("acTL"u8))
                {
                    if (length != 8 || expected != 0 || sawIdat)
                        throw new InvalidDataException("Invalid APNG animation header.");
                    expected = BinaryPrimitives.ReadInt32BigEndian(data);
                    if (expected < 1 || expected > MaxFrames - timeline.Count)
                        throw new InvalidDataException("The APNG exceeds the timeline's frame limit.");
                    ValidateCanvas(width, height, timeline.Count + expected);
                    canvas = new int[width * height];
                }
                else if (type.SequenceEqual("PLTE"u8) || type.SequenceEqual("tRNS"u8))
                {
                    if (sawIdat || hasPixels) throw new InvalidDataException("APNG palette data must precede pixels.");
                    if (type.SequenceEqual("PLTE"u8)) palette = data;
                    else transparency = data;
                }
                else if (type.SequenceEqual("fcTL"u8))
                {
                    if (length != 26 || expected == 0) throw new InvalidDataException("Invalid APNG frame header.");
                    CheckSequence(data);
                    FinishFrame();
                    if (decoded.Count >= expected) throw new InvalidDataException("The APNG has too many frames.");
                    int w = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4));
                    int h = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(8));
                    int x = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(12));
                    int y = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16));
                    if (w < 1 || h < 1 || x < 0 || y < 0 || w > width - x || h > height - y ||
                        data[24] > 2 || data[25] > 1)
                        throw new InvalidDataException("Invalid APNG frame rectangle or blending mode.");
                    usesIdat = !sawIdat;
                    if (usesIdat && (decoded.Count != 0 || x != 0 || y != 0 || w != width || h != height))
                        throw new InvalidDataException("The APNG's first PNG frame must cover its canvas.");
                    int numerator = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(20));
                    int denominator = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(22));
                    int delay = (int)Math.Round(1000.0 * numerator / (denominator == 0 ? 100 : denominator));
                    control = new ApngControl(w, h, x, y, delay, data[24], data[25]);
                    frame = new MemoryStream();
                    hasPixels = false;
                }
                else if (type.SequenceEqual("IDAT"u8))
                {
                    if (expected == 0) throw new InvalidDataException("This is a still PNG, not an animation.");
                    sawIdat = true;
                    if (frame != null)
                    {
                        if (!usesIdat) throw new InvalidDataException("Unexpected APNG default-image pixels.");
                        AppendPixels(data);
                    }
                }
                else if (type.SequenceEqual("fdAT"u8))
                {
                    if (length < 4 || frame == null || usesIdat || !sawIdat)
                        throw new InvalidDataException("APNG frame data is missing its frame header.");
                    CheckSequence(data);
                    AppendPixels(data.AsSpan(4));
                }
                else if (type.SequenceEqual("IEND"u8))
                {
                    if (length != 0) throw new InvalidDataException("Invalid APNG end chunk.");
                    FinishFrame();
                    sawEnd = true;
                    break;
                }
            }
            if (!sawEnd || !sawIdat || expected == 0 || decoded.Count != expected)
                throw new InvalidDataException("The APNG did not contain its declared animation frames.");
            cancellationToken.ThrowIfCancellationRequested();
            timeline.frames.AddRange(decoded);
            timeline.IsModified = true;
            return decoded.Count;
        }
        catch
        {
            foreach (var item in decoded) item.Image.Dispose();
            throw;
        }
        finally { frame?.Dispose(); }

        void CheckSequence(ReadOnlySpan<byte> data)
        {
            if (BinaryPrimitives.ReadInt32BigEndian(data) != sequence++)
                throw new InvalidDataException("The APNG frame chunks are out of order.");
        }

        void AppendPixels(ReadOnlySpan<byte> data)
        {
            if (!hasPixels)
            {
                frame.Write(PngSignature);
                Span<byte> header = stackalloc byte[13];
                ihdr.CopyTo(header);
                Put(header, control.W);
                Put(header[4..], control.H);
                WriteChunk(frame, "IHDR"u8, header);
                if (palette != null) WriteChunk(frame, "PLTE"u8, palette);
                if (transparency != null) WriteChunk(frame, "tRNS"u8, transparency);
                hasPixels = true;
            }
            if (frame.Length + data.Length > MaximumCelBytes)
                throw new InvalidDataException("The compressed APNG frame is too large.");
            WriteChunk(frame, "IDAT"u8, data);
        }

        void FinishFrame()
        {
            if (frame == null) return;
            if (!hasPixels) throw new InvalidDataException("The APNG has a frame without pixels.");
            cancellationToken.ThrowIfCancellationRequested();
            WriteChunk(frame, "IEND"u8, ReadOnlySpan<byte>.Empty);
            frame.Position = 0;
            using var decodedFrame = new SD.Bitmap(frame);
            if (decodedFrame.Width != control.W || decodedFrame.Height != control.H)
                throw new InvalidDataException("APNG frame pixels do not match the frame header.");
            int[] source = Px.Get(decodedFrame);
            int[] previous = control.Dispose == 2 ? (int[])canvas.Clone() : null;
            for (int y = 0; y < control.H; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int destination = (control.Y + y) * width + control.X;
                int offset = y * control.W;
                if (control.Blend == 0) Array.Copy(source, offset, canvas, destination, control.W);
                else for (int x = 0; x < control.W; x++) canvas[destination + x] = Px.Over(canvas[destination + x], source[offset + x]);
            }

            var bitmap = Px.Make(width, height);
            try { Px.Set(bitmap, canvas); }
            catch { bitmap.Dispose(); throw; }
            decoded.Add(NewFrame(bitmap, control.Delay));
            if (control.Dispose == 1)
                for (int y = 0; y < control.H; y++) Array.Clear(canvas, (control.Y + y) * width + control.X, control.W);
            else if (control.Dispose == 2) canvas = previous;
            frame.Dispose();
            frame = null;
        }
    }
}
