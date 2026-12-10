// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class JpegSourceProtectionTests
{
    [Fact]
    public void Scans_Do_Not_Mistake_Stuffed_Bytes_Or_Restart_Markers_For_Photo_Metadata()
    {
        byte[] beforeEnd = { 255, 216, 255, 218, 0, 2, 33, 255, 0, 225, 255, 209, 8 };
        byte[] untagged = [.. beforeEnd, 255, 217];
        Assert.False(JpegSourceProtection.MayLoseData(untagged));
        byte[] late = [.. beforeEnd, 255, 225, 0, 8, 69, 120, 105, 102, 0, 0, 255, 217];
        Assert.True(JpegSourceProtection.MayLoseData(late));
        Assert.True(JpegSourceProtection.MayLoseData(untagged.AsSpan(0, untagged.Length - 1)));
    }

    [AvaloniaFact]
    public void Open_And_Save_As_Protect_The_Tagged_Original_But_An_Explicit_Copy_Is_Untagged()
    {
        string dir = Directory.CreateTempSubdirectory("gmpdt-jpeg-source-").FullName;
        string raw = Path.Combine(dir, "plain.jpg"), tagged = Path.Combine(dir, "camera.jpg"),
            copy = Path.Combine(dir, "copy.jpg");
        var main = new MainWindow();
        try
        {
            using (var pixels = Px.Make(8, 8)) DocumentIo.Export(pixels, raw);
            byte[] encoded = File.ReadAllBytes(raw);
            int start = 2;
            // Remove encoder-created APP segments from this fixture prefix.
            while (encoded[start] == 0xff && encoded[start + 1] is >= 0xe0 and <= 0xef)
                start += 2 + BinaryPrimitives.ReadUInt16BigEndian(encoded.AsSpan(start + 2));
            byte[] bare = [255, 216, .. encoded.AsSpan(start)];
            File.WriteAllBytes(raw, bare);
            using (var plain = DocumentIo.Open(raw))
            {
                Assert.False(JpegSourceProtection.Applies(plain));
                Assert.Equal(raw, plain.FilePath);
            }
            byte[] exif = [.. "Exif\0\0II"u8, 42, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            byte[] data = [255, 216, 255, 225, 0, (byte)(exif.Length + 2), .. exif, .. bare.AsSpan(2)];
            File.WriteAllBytes(tagged, data);

            main.Show();
            main.ExecuteAutomation("open_image", JsonSerializer.SerializeToElement(new { path = tagged }));
            var document = main.FindControl<DocumentView>("View")!.Document;
            Assert.True(JpegSourceProtection.Applies(document));
            Assert.True(string.IsNullOrEmpty(document.FilePath)); // Ctrl+S opens a picker.
            var same = Path.Combine(dir, ".", Path.GetFileName(tagged));
            Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(document, same));
            Assert.Throws<InvalidOperationException>(() => main.ExecuteAutomation("save_as",
                JsonSerializer.SerializeToElement(new { path = same, overwrite = true })));
            Assert.Equal(data, File.ReadAllBytes(tagged));

            var reply = JsonSerializer.SerializeToElement(main.ExecuteAutomation("save_as",
                JsonSerializer.SerializeToElement(new { path = copy })));
            Assert.Contains("not copied", reply.GetProperty("metadataWarning").GetString());
            Assert.True(File.ReadAllBytes(copy).AsSpan().IndexOf("Exif\0\0"u8) < 0);
            using var reopened = DocumentIo.Open(copy);
            Assert.Equal(8, reopened.W);
            Assert.Equal(data, File.ReadAllBytes(tagged));
        }
        finally
        {
            main.Close();
            foreach (var file in new[] { raw, tagged, copy }) File.Delete(file);
            Directory.Delete(dir);
        }
    }
}
