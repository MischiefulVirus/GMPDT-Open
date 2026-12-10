// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AbrBrushImportTests
{
    // All ABR bytes in this suite are generated here from small, original mask patterns.
    private static byte[] Join(params byte[][] chunks) => chunks.SelectMany(x => x).ToArray();
    private static byte[] Short(int n) { var b = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)n); return b; }
    private static byte[] Int(int n) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, n); return b; }
    private static byte[] Chunk(byte[] payload) => Join(Int(payload.Length), payload);
    private static byte[] Aligned(byte[] b) => Join(b, new byte[(-b.Length) & 3]);
    private static byte[] Bitmap(int w, int h, int depth, int mode, params byte[] rowData) =>
        Join(Int(-5), Int(-7), Int(h - 5), Int(w - 7), Short(depth), new[] { (byte)mode }, rowData);
    private static byte[] Legacy(int v, params byte[][] records) => Join(Short(v), Short(records.Length), Join(records));
    private static byte[] SampleRecord(int v, string name, byte[] bitmap)
    {
        var text = Encoding.BigEndianUnicode.GetBytes(name + "\0");
        return Join(Short(2), Chunk(Join(new byte[4], Short(13),
            v == 2 ? Join(Int(text.Length / 2), text) : Array.Empty<byte>(), new byte[9], bitmap)));
    }
    private static byte[] Modern(int v, int sub, params byte[][] images)
    {
        byte[] Section(string tag, byte[] payload) => Join("8BIM"u8.ToArray(),
            Encoding.ASCII.GetBytes(tag), Int(payload.Length), Aligned(payload));
        return Join(Short(v), Short(sub), Section("desc", new byte[3]), Section("samp", Join(images.Select((mask, i) =>
        {
            var id = Encoding.ASCII.GetBytes("test-id-" + i);
            var entry = Join(new[] { (byte)id.Length }, id, new byte[sub == 1 ? 10 : 264], mask);
            return Join(Int(entry.Length), Aligned(entry));
        }).ToArray())));
    }

    [AvaloniaFact]
    public void MultiTipImport_uses_editor_entrypoint_keeps_original_selects_first_and_resolves_names()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-abr-");
        var store = new CustomBrushLibrary(Path.Combine(folder.FullName, "brushes"));
        var editor = new MainWindow { CustomBrushStore = store };
        try
        {
            store.Save(new BrushPreset("Nib", Grain: .6f));
            var file = Legacy(2, SampleRecord(2, "Nib", Bitmap(2, 2, 8, 0, 0, 127, 255, 7)),
                Join(Short(1), Chunk(new byte[14])),
                SampleRecord(2, "NIB", Bitmap(2, 2, 8, 0, 200, 100, 0, 255)));
            string path = Path.Combine(folder.FullName, "Test.ABR");
            File.WriteAllBytes(path, file);
            Assert.True(editor.TryImportBrushFile(path, out var error), error);
            Assert.Equal("Nib (import)", editor.CurrentBrush.Name);
            Assert.Equal(new byte[] { 0, 127, 255, 7 }, editor.CurrentBrush.Tip);
            Assert.Equal(13, editor.CurrentBrush.DefaultSpacing);
            Assert.Equal(file, File.ReadAllBytes(path));
            var durable = store.Load();
            Assert.Equal(3, durable.Count);
            Assert.Equal(.6f, durable.Single(p => p.Name == "Nib").Grain);
            Assert.Equal(new byte[] { 200, 100, 0, 255 }, durable.Single(p => p.Name == "NIB (import 2)").Tip);
        }
        finally { editor.Close(); folder.Delete(true); }
    }

    [Theory]
    [InlineData(6, 1)]
    [InlineData(6, 2)]
    [InlineData(10, 1)]
    [InlineData(10, 2)]
    public void Modern_resources_and_padded_entries_decode_PackBits_and_both_16bit_ranges(int version, int sub)
    {
        var rle = Bitmap(3, 2, 8, 1, 0, 2, 0, 4, 254, 20, 2, 0, 128, 255);
        var half = Bitmap(3, 1, 16, 0, 0, 0, 64, 0, 128, 0);
        var full = Bitmap(3, 1, 16, 1, 0, 7, 5, 0, 0, 128, 0, 255, 255);
        var pack = AbrBrushImport.Decode(Modern(version, sub, rle, half, full), "Mine");
        Assert.Equal(3, pack.Tips.Count);
        Assert.Equal("Mine tip 1", pack.Tips[0].Name);
        Assert.Equal(new byte[] { 20, 20, 20, 0, 128, 255, 0, 0, 0 }, pack.Tips[0].Tip);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 128, 255, 0, 0, 0 }, pack.Tips[1].Tip);
        Assert.Equal(pack.Tips[1].Tip, pack.Tips[2].Tip);
    }

    [Fact]
    public void V1_oversize_tip_is_averaged_and_letterboxed_at_native_resolution()
    {
        var pixels = Enumerable.Range(0, 512).Select(i => (byte)(i % 2 == 0 ? 0 : 255)).ToArray();
        var brush = Assert.Single(AbrBrushImport.Decode(Legacy(1, SampleRecord(1, "",
            Bitmap(512, 1, 8, 0, pixels))), "Pack").Tips);
        Assert.Equal("Pack tip 1", brush.Name);
        Assert.Equal(256, brush.TipWidth);
        Assert.Equal(256, brush.TipHeight);
        Assert.Equal(256, brush.Tip.Count(a => a == 128));
        Assert.All(brush.Tip.Skip(127 * 256).Take(256), a => Assert.Equal((byte)128, a));
    }

    [AvaloniaFact]
    public void Truncation_in_second_record_rejects_whole_import_without_touching_library()
    {
        var folder = Directory.CreateTempSubdirectory("gmpdt-abr-partial-");
        var store = new CustomBrushLibrary(Path.Combine(folder.FullName, "brushes"));
        var editor = new MainWindow { CustomBrushStore = store };
        try
        {
            store.Save(new BrushPreset("Keep"));
            var start = editor.CurrentBrush;
            string path = Path.Combine(folder.FullName, "partial.abr");
            var item = SampleRecord(2, "One", Bitmap(2, 1, 8, 0, 1, 2));
            File.WriteAllBytes(path, Legacy(2, item, item)[..^1]);
            Assert.False(editor.TryImportBrushFile(path, out var error));
            Assert.NotEmpty(error);
            Assert.Same(start, editor.CurrentBrush);
            Assert.Equal("Keep", Assert.Single(store.Load()).Name);
        }
        finally { editor.Close(); folder.Delete(true); }
    }

    [Fact]
    public void Unsupported_or_out_of_bounds_inputs_explain_why_they_are_not_imported()
    {
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Modern(11, 1), "Test"));
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Legacy(1, Join(Short(1), Chunk(new byte[14]))), "Test"));
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Modern(6, 2, Bitmap(4097, 1, 8, 0)), "Test"));
        Assert.Throws<InvalidDataException>(() => AbrBrushImport.Decode(Modern(6, 2, Bitmap(2, 1, 8, 1, 0, 2, 253, 1)), "Test"));
    }
}
