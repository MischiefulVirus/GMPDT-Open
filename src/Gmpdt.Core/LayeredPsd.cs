// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace PaintClone
{
    /// <summary>Layered PSD v1 interchange for 8-bit RGB raster documents.
    /// See https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/ .</summary>
    internal static partial class LayeredPsd
    {
        private const int MaxSide = 30_000;
        private const long MaxLayerPixels = 48_000_000;
        private const long MaxFileSize = 256 * 1024 * 1024;
        private const int MaxRecords = 2048;
        private const int MaxName = 4096;
        private static readonly Encoding Unicode = new UnicodeEncoding(true, false, true);
        private static readonly Dictionary<string, BlendMode> BlendModes = new()
        {
            ["norm"] = BlendMode.Normal, ["mul "] = BlendMode.Multiply, ["lddg"] = BlendMode.Additive,
            ["idiv"] = BlendMode.ColorBurn, ["div "] = BlendMode.ColorDodge, ["over"] = BlendMode.Overlay,
            ["diff"] = BlendMode.Difference, ["lite"] = BlendMode.Lighten, ["dark"] = BlendMode.Darken,
            ["scrn"] = BlendMode.Screen, ["lbrn"] = BlendMode.LinearBurn, ["dkCl"] = BlendMode.DarkerColor,
            ["lgCl"] = BlendMode.LighterColor, ["sLit"] = BlendMode.SoftLight, ["vLit"] = BlendMode.VividLight,
            ["lLit"] = BlendMode.LinearLight, ["pLit"] = BlendMode.PinLight, ["hMix"] = BlendMode.HardMix,
            ["fdiv"] = BlendMode.Divide, ["hue "] = BlendMode.Hue, ["sat "] = BlendMode.Saturation,
            ["colr"] = BlendMode.Color, ["lum "] = BlendMode.Luminosity,
        };
        private static readonly Dictionary<BlendMode, string> PsdBlendModes =
            BlendModes.ToDictionary(kv => kv.Value, kv => kv.Key);
        private static readonly short[] ColorChannels = { 0, 1, 2, -1 };

        private readonly record struct Bounds(int Top, int Left, int Bottom, int Right)
        {
            internal int Width => (int)((long)Right - Left);
            internal int Height => (int)((long)Bottom - Top);
            internal long Area => (long)Width * Height;
            internal bool InCanvas(int w, int h) => Top >= 0 && Left >= 0 && Bottom <= h && Right <= w;

            internal void Validate()
            {
                long w = (long)Right - Left, h = (long)Bottom - Top;
                if (w < 0 || h < 0 || w > MaxSide || h > MaxSide || w * h > MaxLayerPixels)
                    throw new InvalidDataException("PSD layer or mask dimensions exceed GMPDT's supported bounds.");
            }
        }

        private sealed class Record
        {
            internal Bounds Pixels;
            internal (short Id, uint Length)[] Channels;
            internal string Blend;
            internal string Name;
            internal byte Opacity;
            internal byte Flags;
            internal bool Clipped;
            internal Bounds? Mask;
            internal byte MaskDefault;
            internal byte MaskFlags;
            internal uint Kind;
            internal string GroupBlend;
            internal string FolderId;
            internal string FolderName;
        }

        private sealed class Reader(Stream stream, long end)
        {
            internal long Remaining => end - stream.Position;
            internal void Require(long n)
            {
                if (n < 0 || n > Remaining) throw new InvalidDataException("Truncated or invalid PSD section.");
            }
            internal Reader Take(long n) { Require(n); return new Reader(stream, stream.Position + n); }
            internal Reader Sized() => Take(U32());
            internal void Skip(long n) { Require(n); stream.Position += n; }
            internal void Finish() => stream.Position = end;
            internal byte Byte() { Require(1); return (byte)stream.ReadByte(); }
            internal void Bytes(Span<byte> bytes) { Require(bytes.Length); stream.ReadExactly(bytes); }
            internal byte[] Allocate(int count) { Require(count); var data = new byte[count]; Bytes(data); return data; }
            internal ushort U16() { Span<byte> b = stackalloc byte[2]; Bytes(b); return BinaryPrimitives.ReadUInt16BigEndian(b); }
            internal uint U32() { Span<byte> b = stackalloc byte[4]; Bytes(b); return BinaryPrimitives.ReadUInt32BigEndian(b); }
            internal int I32() => unchecked((int)U32());
            internal string Key() { Span<byte> b = stackalloc byte[4]; Bytes(b); return Encoding.ASCII.GetString(b); }
            internal Bounds ReadBounds() => new Bounds(I32(), I32(), I32(), I32());
            internal void ZeroPadding(int maximum)
            {
                if (Remaining > maximum) throw new InvalidDataException("Unexpected trailing PSD section data.");
                while (Remaining > 0) if (Byte() != 0) throw new InvalidDataException("Invalid PSD section padding.");
            }
        }

        internal static Document Load(string path)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > MaxFileSize)
                throw new NotSupportedException("PSD interchange is limited to 256 MiB files.");
            var input = new Reader(stream, stream.Length);
            if (input.Key() != "8BPS") throw new InvalidDataException("This file does not have a Photoshop PSD signature.");
            if (input.U16() != 1) throw Unsupported("large-document PSB or an unknown format revision");
            input.Skip(6);
            int channels = input.U16();
            uint height = input.U32(), width = input.U32();
            CheckSize(width, height);
            if (input.U16() != 8 || input.U16() != 3 || channels is < 3 or > 4)
                throw Unsupported("non-8-bit RGB data or additional color channels");
            input.Sized().Finish(); // Color mode data (unused for RGB).
            var notes = new ImportNotes();
            ReadImageResources(input.Sized(), notes);
            var section = input.Sized();
            var layerInfo = section.Remaining == 0 ? section : section.Sized();
            int count = layerInfo.Remaining == 0 ? 0 : Math.Abs((int)unchecked((short)layerInfo.U16()));
            if (count > MaxRecords) throw Unsupported("too many layer records");
            var records = new Record[count];
            long sourcePixels = 0;
            for (int i = 0; i < count; i++)
            {
                records[i] = ReadRecord(layerInfo, notes);
                sourcePixels += records[i].Pixels.Area + (records[i].Mask?.Area ?? 0);
                if (sourcePixels > 2 * MaxLayerPixels) throw Unsupported("too many source layer pixels");
            }
            AssignFolders(records);
            int rasterCount = records.Count(r => r.Kind == 0);
            if ((long)width * height * Math.Max(1, rasterCount) > MaxLayerPixels)
                throw Unsupported("too many expanded layer pixels");
            var doc = new Document((int)width, (int)height);
            try
            {
                foreach (var record in records)
                {
                    if (record.Kind != 0)
                    {
                        foreach (var channel in record.Channels)
                        {
                            var dummy = layerInfo.Take(channel.Length);
                            if (dummy.Remaining != 0) dummy.U16();
                            dummy.ZeroPadding(0);
                        }
                        continue;
                    }
                    if (!BlendModes.TryGetValue(record.Blend, out var blend)) throw Unsupported($"blend mode '{record.Blend}'");
                    if ((record.Flags & 0x18) == 0x18) throw Unsupported("a non-raster layer without editable pixels");
                    if (!record.Pixels.InCanvas(doc.W, doc.H) && record.Pixels.Area > 0)
                        throw Unsupported("layer pixels outside the canvas");
                    var pixelData = new int[checked(doc.W * doc.H)];
                    if (!record.Channels.Any(c => c.Id == -1))
                        ForBounds(record.Pixels, doc.W, (i, _) => pixelData[i] = unchecked((int)0xff000000));
                    byte[] mask = null;
                    foreach (var channel in record.Channels)
                    {
                        var data = layerInfo.Take(channel.Length);
                        if (channel.Id == -2)
                        {
                            if (record.Mask is not Bounds rect) throw new InvalidDataException("PSD raster mask is missing its bounds.");
                            mask = new byte[pixelData.Length];
                            if (record.MaskDefault != 0) Array.Fill(mask, record.MaskDefault);
                            // A mask may extend beyond a layer's pixel rectangle. GMPDT stores
                            // its editable mask at canvas dimensions, so reject off-canvas masks.
                            if (rect.Area > 0 && !rect.InCanvas(doc.W, doc.H)) throw Unsupported("raster masks outside the canvas");
                            var plane = ReadPlane(data, rect.Width, rect.Height);
                            ForBounds(rect, doc.W, (i, s) => mask[i] = plane[s]);
                        }
                        else
                        {
                            int shift = channel.Id switch { 0 => 16, 1 => 8, 2 => 0, -1 => 24, _ => throw Unsupported("additional layer channels") };
                            var plane = ReadPlane(data, record.Pixels.Width, record.Pixels.Height);
                            ForBounds(record.Pixels, doc.W, (i, s) => pixelData[i] |= plane[s] << shift);
                        }
                    }
                    if (record.Mask != null && mask == null) throw new InvalidDataException("PSD raster mask is missing its channel.");
                    var bmp = Px.Make(doc.W, doc.H);
                    try
                    {
                        Px.Set(bmp, pixelData);
                        doc.Layers.Add(new Layer(bmp, record.Name)
                        {
                            Blend = blend,
                            Opacity = record.Opacity / 255f,
                            Visible = (record.Flags & 2) == 0,
                            Settings = new LayerSettings(AlphaLock: (record.Flags & 1) != 0, Clipped: record.Clipped,
                                FolderId: record.FolderId, FolderName: record.FolderName),
                            RasterMask = mask,
                            RasterMaskEnabled = (record.MaskFlags & 2) == 0,
                        });
                    }
                    catch { bmp.Dispose(); throw; }
                }
                layerInfo.ZeroPadding(3);
                if (section.Remaining > 0) ReadGlobalMask(section.Sized(), notes);
                while (section.Remaining >= 12)
                {
                    string signature = section.Key(), key = section.Key();
                    if (signature is not ("8BIM" or "8B64")) throw new InvalidDataException("Invalid PSD global layer block.");
                    var block = section.Sized();
                    if (key is not ("Patt" or "Pat2" or "Pat3" or "Anno" or "Txt2" or "Mtrn" or "Mt16" or "Mt32" or "Lr16" or "Lr32" or "Layr"))
                        throw Unsupported($"global layer block '{key}'");
                    if (key is "Lr16" or "Lr32" or "Layr") throw Unsupported("alternative layer records");
                    if (block.Remaining > 0 && key is ("Patt" or "Pat2" or "Pat3" or "Anno" or "Txt2"))
                        notes.Add("Photoshop pattern definitions, annotations, or private text data were not copied.");
                    block.Finish();
                }
                section.ZeroPadding(3);
                if (doc.Layers.Count == 0)
                {
                    if (!notes.HasRealMerged) throw Unsupported("a document without usable raster layers or a saved composite");
                    doc.Layers.Add(new Layer(ReadComposite(input, doc.W, doc.H, channels), "Background"));
                    notes.CompositeOnly = true;
                }
                doc.Cur = doc.Layers.Count - 1;
                doc.Commit("Open Photoshop Document");
                doc.MarkSaved();
                notes.Attach(doc, path);
                return doc;
            }
            catch { doc.Dispose(); throw; }
        }

        private static void AssignFolders(Record[] records)
        {
            // Both PSD and GMPDT records are stored bottom-to-top. In PSD, the
            // anonymous type-3 marker sits below the children and the named
            // folder record sits above them; scan backwards to assign names.
            string groupId = null, groupName = null;
            int children = 0;
            for (int i = records.Length - 1; i >= 0; i--)
            {
                var record = records[i];
                if (record.Kind == 0)
                {
                    record.FolderId = groupId;
                    record.FolderName = groupName;
                    if (groupId != null) children++;
                }
                else if (record.Kind == 3)
                {
                    if (groupId == null) throw new InvalidDataException("PSD group divider has no matching group.");
                    if (children == 0) throw Unsupported("empty folders");
                    groupId = groupName = null;
                }
                else
                {
                    if (groupId != null) throw Unsupported("nested folders");
                    if ((record.GroupBlend ?? record.Blend) != "pass" || record.Opacity != 255 ||
                        (record.Flags & 2) != 0 || record.Clipped || record.Mask != null)
                        throw Unsupported("isolated, hidden, clipped, translucent, or masked folders");
                    groupId = Guid.NewGuid().ToString("N");
                    groupName = record.Name;
                    children = 0;
                }
                if (record.Kind != 0 && (record.Pixels.Area != 0 || record.Mask != null))
                    throw Unsupported("folders with pixel or mask data");
            }
            if (groupId != null) throw new InvalidDataException("PSD group has no bounding divider.");
        }

        private static Record ReadRecord(Reader input, ImportNotes notes)
        {
            var record = new Record { Pixels = input.ReadBounds() };
            record.Pixels.Validate();
            int count = input.U16();
            if (count > 5) throw Unsupported("more than five channels in a layer");
            record.Channels = new (short, uint)[count];
            var ids = new HashSet<short>();
            for (int i = 0; i < count; i++)
            {
                short id = unchecked((short)input.U16());
                if (id is < -2 or > 2) throw Unsupported("vector masks or additional layer channels");
                if (!ids.Add(id)) throw new InvalidDataException("Duplicate PSD layer channel.");
                record.Channels[i] = (id, input.U32());
            }
            if (input.Key() != "8BIM") throw new InvalidDataException("Invalid PSD layer signature.");
            record.Blend = input.Key();
            // ImageMagick's little-endian writer can reverse blend keys.
            // Normalize only known keys; always write Adobe-standard spellings.
            if (!BlendModes.ContainsKey(record.Blend) && record.Blend != "pass")
            {
                string reversed = new string(record.Blend.Reverse().ToArray());
                if (BlendModes.ContainsKey(reversed)) record.Blend = reversed;
            }
            record.Opacity = input.Byte();
            int clipped = input.Byte();
            if (clipped > 1) throw new InvalidDataException("Invalid PSD layer clipping setting.");
            record.Clipped = clipped == 1;
            record.Flags = input.Byte();
            input.Skip(1);
            var extra = input.Sized();
            var mask = extra.Sized();
            if (mask.Remaining > 0)
            {
                if (mask.Remaining is not (18 or 20)) throw Unsupported("mask density, feathering, or vector masks");
                var rect = mask.ReadBounds();
                rect.Validate();
                record.Mask = rect;
                record.MaskDefault = mask.Byte();
                record.MaskFlags = mask.Byte();
                if (record.MaskDefault is not (0 or 255) || (record.MaskFlags & ~3) != 0)
                    throw Unsupported("nonstandard raster mask settings");
                // Stored PSD rectangles already use document coordinates; bit 0 links
                // mask moves to layer moves rather than changing the stored origin.
                if ((record.MaskFlags & 1) == 0)
                    notes.Add("An unlinked Photoshop raster mask now uses GMPDT's linked canvas-mask model. Check alignment when moving the artwork.");
                mask.ZeroPadding(2);
            }
            var ranges = extra.Sized();
            if (ranges.Remaining % 4 != 0 || ranges.Remaining > 64) throw Unsupported("nonstandard blend ranges");
            while (ranges.Remaining > 0)
                if (ranges.U32() != 0x0000ffff) throw Unsupported("custom blend ranges");
            int nameSize = extra.Byte();
            record.Name = Encoding.Latin1.GetString(extra.Allocate(nameSize));
            extra.Skip((4 - ((nameSize + 1) % 4)) % 4);
            while (extra.Remaining >= 12)
            {
                if (extra.Key() is not ("8BIM" or "8B64")) throw new InvalidDataException("Invalid PSD layer block.");
                string key = extra.Key();
                uint blockSize = extra.U32();
                var block = extra.Take(blockSize);
                switch (key)
                {
                    case "luni":
                        uint length = block.U32();
                        if (length > MaxName) throw Unsupported("very long layer names");
                        record.Name = Unicode.GetString(block.Allocate(checked((int)length * 2))).TrimEnd('\0');
                        break;
                    case "lsct": case "lsdk":
                        record.Kind = block.U32();
                        if (record.Kind > 3) throw Unsupported("unknown folder type");
                        if (record.Kind == 2) notes.Add("A Photoshop folder was collapsed. GMPDT imports the folder and its layers, not the collapsed UI state.");
                        if (block.Remaining >= 8)
                        {
                            if (block.Key() != "8BIM") throw new InvalidDataException("Invalid PSD folder blend signature.");
                            record.GroupBlend = block.Key();
                        }
                        if (block.Remaining >= 4 && block.U32() != 0) throw Unsupported("animation scene folders");
                        break;
                    case "lyid": case "lclr": case "lnsr": case "shmd": case "fxrp":
                    case "lmgm": case "clbl": case "infx": case "tsly": case "knko": case "lspf":
                        // Identity and editor metadata; compositing switches must remain
                        // at their Photoshop defaults for a plain editable raster layer.
                        ValidateLayerMetadata(key, block, record, notes);
                        break;
                    case "iOpa":
                        if (block.Byte() != 255) throw Unsupported("a separate fill opacity");
                        break;
                    default:
                        throw new NotSupportedException($"This PSD contains {DescribeLayerBlock(key)}. GMPDT did not flatten it. Rasterize those layers in a separate copy using a compatible editor, or export a flattened sRGB PNG. Keep the original PSD.");
                }
                block.Finish();
                if ((blockSize & 1) != 0 && extra.Remaining > 0) extra.Skip(1);
            }
            extra.ZeroPadding(3);
            if (record.Kind == 0 && record.Pixels.Area > 0 && !new short[] { 0, 1, 2 }.All(id => ids.Contains(id)))
                throw new InvalidDataException("PSD raster layer is missing an RGB channel.");
            if (record.Kind == 0 && record.Name.Length == 0) record.Name = "Layer";
            return record;
        }

        private static void ValidateLayerMetadata(string key, Reader block, Record record, ImportNotes notes)
        {
            switch (key)
            {
                case "clbl": case "tsly":
                    if (block.Byte() != 1) throw Unsupported($"non-default compositing setting '{key}'");
                    break;
                case "infx": case "knko":
                    if (block.Byte() != 0) throw Unsupported($"non-default compositing setting '{key}'");
                    break;
                case "lspf":
                    uint locks = block.U32();
                    if ((locks & ~1u) != 0) throw Unsupported("position or pixel locks other than alpha lock");
                    record.Flags |= (byte)locks;
                    break;
                case "lclr":
                    if (block.U16() != 0) notes.Add("Photoshop layer color labels were not copied. You can set new labels in GMPDT.");
                    break;
                case "shmd":
                    if (block.U32() != 0) notes.Add("Private Photoshop layer metadata was not copied.");
                    break;
                case "lmgm":
                    if (block.Byte() > 1) throw Unsupported("a nonstandard Photoshop global layer-mask setting");
                    break;
                case "lyid": case "lnsr": case "fxrp":
                    if (block.Remaining != 0)
                        notes.Add("Photoshop's original layer IDs, name-source markers, or transform reference points were not copied.");
                    break;
            }
        }

        private static void ForBounds(Bounds bounds, int canvasWidth, Action<int, int> copy)
        {
            if (bounds.Area == 0) return;
            int index = 0;
            for (int y = bounds.Top; y < bounds.Bottom; ++y)
            {
                int row = y * canvasWidth;
                for (int x = bounds.Left; x < bounds.Right; ++x) copy(row + x, index++);
            }
        }

        private static byte[] ReadPlane(Reader reader, int width, int height)
        {
            if (width == 0 || height == 0)
            {
                if (reader.Remaining != 0) reader.U16();
                reader.ZeroPadding(0);
                return Array.Empty<byte>();
            }
            var result = ReadPlanes(reader, width, height, 1);
            reader.ZeroPadding(1);
            return result;
        }

        private static byte[] ReadPlanes(Reader reader, int width, int height, int channels)
        {
            int rowCount = checked(height * channels);
            int count = checked(width * rowCount);
            ushort compression = reader.U16();
            switch (compression)
            {
                case 0:
                    return reader.Allocate(count);
                case 1:
                    reader.Require(rowCount * 2L);
                    var lengths = new ushort[rowCount];
                    long total = 0;
                    for (int row = 0; row < rowCount; row++) total += lengths[row] = reader.U16();
                    reader.Require(total);
                    var pixels = new byte[count];
                    for (int row = 0; row < rowCount; row++)
                    {
                        var encoded = reader.Take(lengths[row]);
                        Unpack(encoded, pixels.AsSpan(row * width, width));
                    }
                    return pixels;
                case 2: case 3:
                    using (var compressed = new MemoryStream(reader.Allocate(checked((int)reader.Remaining))))
                    using (var inflate = new ZLibStream(compressed, CompressionMode.Decompress))
                    {
                        var plane = new byte[count];
                        inflate.ReadExactly(plane);
                        if (inflate.ReadByte() != -1) throw new InvalidDataException("PSD ZIP channel is larger than its rectangle.");
                        if (compression == 3)
                            for (int row = 0; row < rowCount; row++)
                                for (int x = 1, i = row * width + 1; x < width; x++, i++)
                                    plane[i] = unchecked((byte)(plane[i] + plane[i - 1]));
                        return plane;
                    }
                default: throw Unsupported($"unknown channel compression {compression}");
            }
        }

        // Native 16-bit composites encode bytes (not ushort samples) with the same
        // PackBits row grammar as the 8-bit layered reader. Never cross a row boundary.
        internal static void ReadPackBitsRow(Stream input, int encodedLength, Span<byte> row)
        {
            if (encodedLength <= 0 || encodedLength > input.Length - input.Position)
                throw new InvalidDataException("Invalid PSD RLE row length.");
            Unpack(new Reader(input, input.Position + encodedLength), row);
        }

        private static void Unpack(Reader data, Span<byte> row)
        {
            int i = 0;
            while (data.Remaining > 0)
            {
                int op = unchecked((sbyte)data.Byte());
                if (op == -128 || (op == 0 && i == row.Length && data.Remaining == 0)) continue;
                int count = Math.Abs(op) + 1;
                if (count > row.Length - i) throw new InvalidDataException("PSD RLE row exceeds its width.");
                if (op >= 0) data.Bytes(row.Slice(i, count));
                else row.Slice(i, count).Fill(data.Byte());
                i += count;
            }
            if (i != row.Length) throw new InvalidDataException("PSD RLE row is shorter than its width.");
        }

        private static Bitmap ReadComposite(Reader reader, int width, int height, int channels)
        {
            var planes = ReadPlanes(reader, width, height, channels);
            reader.ZeroPadding(1);
            int area = checked(width * height);
            var pixels = new int[area];
            for (int i = 0; i < pixels.Length; i++)
            {
                int alpha = channels == 4 ? planes[i + area * 3] : 255;
                pixels[i] = (alpha << 24) |
                    (UnmatteWhite(planes[i], alpha) << 16) |
                    (UnmatteWhite(planes[i + area], alpha) << 8) |
                    UnmatteWhite(planes[i + area * 2], alpha);
            }
            var bmp = Px.Make(width, height);
            try { Px.Set(bmp, pixels); return bmp; }
            catch { bmp.Dispose(); throw; }
        }

        // Photoshop stores the merged preview composited over white plus a
        // separate alpha channel. Individual layer pixels are straight RGBA.
        private static int UnmatteWhite(int component, int alpha) =>
            alpha == 0 ? 0 : Math.Clamp(((component - (255 - alpha)) * 255 + alpha / 2) / alpha, 0, 255);

        private static void CheckSize(long width, long height)
        {
            if (width < 1 || height < 1 || width > MaxSide || height > MaxSide || width * height > MaxLayerPixels)
                throw Unsupported("canvas dimensions beyond the supported raster bounds");
        }

        private static NotSupportedException Unsupported(string feature) =>
            new NotSupportedException($"GMPDT's 8-bit RGB PSD interchange does not support {feature}. Keep the original file; no layers were silently flattened.");

        private sealed class Writer(Stream stream)
        {
            internal void Byte(byte value) => stream.WriteByte(value);
            internal void Key(string value) => stream.Write(Encoding.ASCII.GetBytes(value));
            internal void Bytes(ReadOnlySpan<byte> bytes) => stream.Write(bytes);
            internal void U16(ushort value)
            {
                Span<byte> b = stackalloc byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(b, value); Bytes(b);
            }
            internal void U32(uint value)
            {
                Span<byte> b = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(b, value); Bytes(b);
            }
            internal void Bounds(Bounds bounds)
            {
                U32(unchecked((uint)bounds.Top)); U32(unchecked((uint)bounds.Left));
                U32(unchecked((uint)bounds.Bottom)); U32(unchecked((uint)bounds.Right));
            }
            internal long Begin() { long start = stream.Position; U32(0); return start; }
            internal void End(long start, int alignment = 1)
            {
                long size = stream.Position - start - 4;
                int pad = (int)((alignment - size % alignment) % alignment);
                while (pad-- > 0) Byte(0);
                long end = stream.Position;
                stream.Position = start;
                U32(checked((uint)(end - start - 4)));
                stream.Position = end;
            }
            internal void Tagged(string key, Action write)
            {
                Key("8BIM"); Key(key);
                long size = Begin(); write(); End(size, 2);
            }
        }

        private sealed record OutputLayer(Layer Layer, Bounds Pixels, string Name, uint Kind);

        internal static void Save(Document doc, string path, bool overwrite = true)
        {
            CheckSize(doc.W, doc.H);
            if (doc.Layers.Count == 0 || doc.Layers.Count > MaxRecords ||
                (long)doc.W * doc.H * doc.Layers.Count > MaxLayerPixels)
                throw Unsupported("this many layers or expanded layer pixels");

            var output = new List<OutputLayer>();
            if (doc.HasDraftLayers)
                throw Unsupported("draft layers on export; keep them in OpenRaster, or remove them from a delivery copy");
            if (doc.Layers.Any(layer => layer.Settings.HasNativeCreativeMetadata))
                throw Unsupported("replaceable artwork frames, editable ink, or layer effect stacks on export; save as OpenRaster or rasterize a delivery copy");
            if (doc.Layers.Any(layer => layer.HasClippedCoverage))
                throw Unsupported("clipped mask or stencil layers on export; save as OpenRaster or flatten a delivery copy");
            var completedFolders = new HashSet<string>();
            string folder = null, folderName = null;
            var canvas = new Bounds(0, 0, doc.H, doc.W);
            long bytes = 4 * canvas.Area;
            for (int i = 0; i < doc.Layers.Count; i++)
            {
                var layer = doc.Layers[i];
                var settings = layer.Settings;
                if (settings.Text != null || settings.Shape != null || settings.Adjustment != null ||
                    settings.LayerEffect != null || settings.EffectStack != null)
                    throw Unsupported("live text, shapes, adjustment layers, or layer effects on export; save as OpenRaster or rasterize a copy");
                if (!PsdBlendModes.ContainsKey(layer.Blend)) throw Unsupported($"GMPDT blend mode '{layer.Blend}'");
                if (layer.Bmp.Width != doc.W || layer.Bmp.Height != doc.H ||
                    (layer.RasterMask != null && layer.RasterMask.LongLength != canvas.Area) ||
                    !float.IsFinite(layer.Opacity) || layer.Opacity is < 0 or > 1)
                    throw new InvalidDataException("Invalid layer or mask dimensions or opacity for PSD export.");
                if (folder != settings.FolderId)
                {
                    if (folder != null) output.Add(new OutputLayer(null, default, folderName, 1));
                    folder = settings.FolderId;
                    folderName = settings.FolderName ?? "Folder";
                    if (folder != null)
                    {
                        if (!completedFolders.Add(folder)) throw Unsupported("non-contiguous folders");
                        output.Add(new OutputLayer(null, default, "</Layer group>", 3));
                    }
                }
                if (folder != null && folderName != (settings.FolderName ?? "Folder"))
                    throw Unsupported("inconsistent folder names");
                var bounds = FindPixels(layer.Bmp);
                output.Add(new OutputLayer(layer, bounds, layer.Name ?? "Layer", 0));
                bytes += 4 * bounds.Area + (layer.RasterMask == null ? 0 : canvas.Area);
            }
            if (folder != null) output.Add(new OutputLayer(null, default, folderName, 1));
            if (output.Count > MaxRecords || output.Any(item => item.Name.Length >= MaxName))
                throw Unsupported("too many records or very long layer names");
            int profileSize = GetImportReport(doc) is { } report ? report.VerifiedSrgb.Length + 13 : 0;
            if (bytes + 20_000L * output.Count + profileSize > MaxFileSize)
                throw Unsupported("a file larger than the 256 MiB interchange limit");

            string destination = CheckImportSaveDestination(doc, path);
            string tmp = Path.Combine(Path.GetDirectoryName(destination), ".gmpdt-psd-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var writer = new Writer(stream);
                    writer.Key("8BPS"); writer.U16(1); writer.Bytes(new byte[6]);
                    writer.U16(4); writer.U32((uint)doc.H); writer.U32((uint)doc.W);
                    writer.U16(8); writer.U16(3); // 8-bit RGB, including merged alpha.
                    writer.U32(0); // No RGB color mode payload.
                    WriteImageResources(writer, doc);
                    long section = writer.Begin(), layers = writer.Begin();
                    writer.U16(unchecked((ushort)-output.Count)); // first merged extra channel is alpha
                    foreach (var item in output) WriteRecord(writer, item, canvas);
                    foreach (var item in output) WriteChannelData(writer, item);
                    writer.End(layers, 2);
                    writer.U32(0); // No global mask.
                    writer.End(section);
                    writer.U16(0); // Raw merged image data.
                    var composite = doc.Composite();
                    foreach (short id in ColorChannels) WriteColorPlane(writer, composite, canvas, id, merged: true);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(tmp, destination, overwrite);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        private static void WriteRecord(Writer writer, OutputLayer item, Bounds canvas)
        {
            var layer = item.Layer;
            writer.Bounds(item.Pixels);
            writer.U16((ushort)(layer?.RasterMask == null ? 4 : 5));
            foreach (short id in ColorChannels)
            {
                writer.U16(unchecked((ushort)id));
                writer.U32(checked((uint)item.Pixels.Area + 2));
            }
            if (layer?.RasterMask != null)
            {
                writer.U16(unchecked((ushort)-2));
                writer.U32(checked((uint)canvas.Area + 2));
            }
            writer.Key("8BIM");
            writer.Key(layer == null ? "norm" : PsdBlendModes[layer.Blend]);
            writer.Byte((byte)(layer == null ? 255 : (int)Math.Round(layer.Opacity * 255f, MidpointRounding.AwayFromZero)));
            writer.Byte((byte)(layer?.Settings.Clipped == true ? 1 : 0));
            writer.Byte((byte)(8 | (layer?.Visible == false ? 2 : 0) |
                (layer?.Settings.AlphaLock == true ? 1 : 0) | (layer == null ? 16 : 0)));
            writer.Byte(0);
            long extra = writer.Begin();
            if (layer?.RasterMask != null)
            {
                writer.U32(20);
                writer.Bounds(canvas);
                writer.Byte(255);
                writer.Byte((byte)(layer.RasterMaskEnabled ? 1 : 3)); // linked; optionally disabled
                writer.U16(0);
            }
            else writer.U32(0);
            writer.U32(0); // Default blending ranges.
            var name = Encoding.ASCII.GetBytes(item.Name);
            int nameLength = Math.Min(name.Length, 255);
            writer.Byte((byte)nameLength);
            writer.Bytes(name.AsSpan(0, nameLength));
            int padding = (4 - ((nameLength + 1) % 4)) % 4;
            for (int i = 0; i < padding; i++) writer.Byte(0);
            writer.Tagged("luni", () =>
            {
                writer.U32((uint)item.Name.Length + 1);
                writer.Bytes(Unicode.GetBytes(item.Name));
                writer.U16(0);
            });
            if (item.Kind != 0)
                writer.Tagged("lsct", () =>
                {
                    writer.U32(item.Kind);
                    if (item.Kind != 3) { writer.Key("8BIM"); writer.Key("pass"); }
                });
            writer.End(extra);
        }

        private static void WriteChannelData(Writer writer, OutputLayer item)
        {
            foreach (short id in ColorChannels)
            {
                writer.U16(0); // Raw plane.
                if (item.Layer != null) WriteColorPlane(writer, item.Layer.Bmp, item.Pixels, id);
            }
            if (item.Layer?.RasterMask is { } mask)
            {
                writer.U16(0);
                writer.Bytes(mask);
            }
        }

        private static unsafe Bounds FindPixels(Bitmap bmp)
        {
            var rectangle = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int left = bmp.Width, top = bmp.Height, right = 0, bottom = 0;
            try
            {
                for (int y = 0; y < bmp.Height; y++)
                {
                    var row = (int*)((byte*)data.Scan0 + (long)y * data.Stride);
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        // Preserve hidden RGB as well as visible pixels.
                        if (row[x] == 0) continue;
                        left = Math.Min(left, x); right = Math.Max(right, x + 1);
                        top = Math.Min(top, y); bottom = y + 1;
                    }
                }
            }
            finally { bmp.UnlockBits(data); }
            return bottom == 0 ? default : new Bounds(top, left, bottom, right);
        }

        private static unsafe void WriteColorPlane(Writer writer, Bitmap bmp, Bounds bounds, short id, bool merged = false)
        {
            if (bounds.Area == 0) return;
            var rectangle = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rectangle, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var buffer = new byte[bounds.Width];
            int shift = id switch { 0 => 16, 1 => 8, 2 => 0, _ => 24 };
            try
            {
                for (int y = bounds.Top; y < bounds.Bottom; y++)
                {
                    var row = (int*)((byte*)data.Scan0 + (long)y * data.Stride) + bounds.Left;
                    for (int x = 0; x < buffer.Length; x++)
                    {
                        int component = (row[x] >> shift) & 255;
                        if (merged && id >= 0)
                        {
                            int alpha = row[x] >>> 24;
                            component = (component * alpha + 255 * (255 - alpha) + 127) / 255;
                        }
                        buffer[x] = (byte)component;
                    }
                    writer.Bytes(buffer);
                }
            }
            finally { bmp.UnlockBits(data); }
        }
    }
}
