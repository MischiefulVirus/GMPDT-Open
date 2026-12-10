// SPDX-License-Identifier: GPL-3.0-or-later
// End-to-end codec plugin tests: packages are built by
// scripts/build-codec-packages.py, installed into throwaway registries, and
// exercised through the same host registry DocumentIo uses. No codec
// implementation is compiled into the host under test.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Gmpdt.Codecs;
using PaintClone;

internal static class Program
{
    private static int _passed, _failed;
    private static string _packages, _legacySamples, _modernSamples, _nativeFixtures;

    private static int Main(string[] args)
    {
        string Arg(string name, string fallback) =>
            args.SkipWhile(a => a != name).Skip(1).FirstOrDefault() is { } v && v.StartsWith("--") == false ? v : fallback;
        _packages = Arg("--packages", "dist/packages");
        _legacySamples = Arg("--legacy-samples", "examples/legacy-codec-pack/samples");
        _modernSamples = Arg("--modern-samples", "examples/modern-codec-pack/samples");
        _nativeFixtures = Arg("--native-fixtures", "");

        Check("base app has no optional codecs before install", () =>
        {
            var reg = new CodecPluginRegistry(TempRoot());
            Assert(reg.ReaderFor("image.qoi") == null, "qoi should be unavailable");
            Assert(reg.ReaderFor("image.sgi") == null, "sgi should be unavailable");
            Assert(reg.List().Length == 0, "registry should start empty");
        });

        Check("legacy package installs and registers 8 codecs", LegacyInstallAndSamples);
        Check("legacy encode/decode round trips", LegacyRoundTrips);
        Check("modern package installs and registers 13 codecs", ModernInstall);
        Check("modern managed round trips + reference samples", ModernManaged);
        Check("modern native codecs encode/decode", ModernNative);
        Check("third-party sample codec installs and round trips", SamplePlugin);
        Check("package validation rejects hostile packages", SecurityRejections);
        Check("update, downgrade guard and removal", UpdateAndRemove);
        Check("old manifest-only packs are rejected", OldManifestRejected);
        Check("worker isolation: misbehaving codecs cannot harm the host", WorkerIsolation);
        Check("extension priority resolution", ExtensionPriority);
        Check("legacy manifest migration", LegacyMigration);
        Check("minimum GMPDT version is enforced with a clear error", MinVersionEnforced);

        Console.WriteLine($"TOTAL passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    // ---------- registry helpers ----------

    private static string TempRoot() =>
        Path.Combine(Path.GetTempPath(), "gmpdt-codec-tests-" + Guid.NewGuid().ToString("N"));

    private static CodecPluginRegistry RegistryWith(string root, params string[] packages)
    {
        var reg = new CodecPluginRegistry(root);
        foreach (var pkg in packages) reg.Install(Path.Combine(_packages, pkg));
        return reg;
    }

    private static CodecImage HostEncodeImage(CodecPluginRegistry reg, string codecId, CodecImage image)
    {
        // Mirror DocumentIo: composite onto white for codecs that cannot store alpha.
        var copy = new CodecImage(image.Width, image.Height, image.Rgba.ToArray(), CodecLimits.Default);
        if (reg.GetCodec(codecId)?.Descriptor.Alpha == "compositeOnWhite")
            CodecBitmapBridge.CompositeOnWhite(copy);
        return copy;
    }

    private static byte[] EncodeViaHost(CodecPluginRegistry reg, string codecId, CodecImage image) =>
        reg.Encode(codecId, HostEncodeImage(reg, codecId, image));

    private static CodecImage Pattern(int w, int h, bool gray = false)
    {
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                byte r = (byte)(x * 13), g = (byte)(y * 11), b = (byte)(x * 7 + y * 5);
                if (gray) { r = g = b = (byte)(x * 13); }
                rgba[i] = r; rgba[i + 1] = g; rgba[i + 2] = b;
                rgba[i + 3] = (byte)((x + y) % 4 == 0 ? 128 : 255);
            }
        return new CodecImage(w, h, rgba, CodecLimits.Default);
    }

    private static void AssertRoundTrip(CodecPluginRegistry reg, string id, CodecImage image, CodecImage expected)
    {
        var bytes = EncodeViaHost(reg, id, image);
        var back = reg.Decode(id, bytes);
        Assert(back.Width == expected.Width && back.Height == expected.Height, $"{id} dimensions");
        if (!back.Rgba.SequenceEqual(expected.Rgba))
        {
            int at = Enumerable.Range(0, Math.Min(back.Rgba.Length, expected.Rgba.Length))
                .FirstOrDefault(i => back.Rgba[i] != expected.Rgba[i], -1);
            Assert(false, $"{id} pixels differ at byte {at}: got {back.Rgba[at]} want {expected.Rgba[at]} (pixel {at / 4})");
        }
    }

    private static CodecImage ExpectedComposite(CodecImage image)
    {
        var copy = new CodecImage(image.Width, image.Height, image.Rgba.ToArray(), CodecLimits.Default);
        CodecBitmapBridge.CompositeOnWhite(copy);
        return copy;
    }

    private static void AssertPixel(CodecImage img, int x, int y, byte r, byte g, byte b, byte a = 255)
    {
        int o = (y * img.Width + x) * 4;
        Assert(img.Rgba[o] == r && img.Rgba[o + 1] == g && img.Rgba[o + 2] == b && img.Rgba[o + 3] == a,
            $"pixel({x},{y}) expected ({r},{g},{b},{a}) got ({img.Rgba[o]},{img.Rgba[o + 1]},{img.Rgba[o + 2]},{img.Rgba[o + 3]})");
    }

    // ---------- legacy ----------

    private static void LegacyInstallAndSamples()
    {
        var reg = RegistryWith(TempRoot(), "gmpdt-legacy-image-formats.gmpdtcodecs");
        Assert(reg.List().Length == 1 && reg.List()[0].Manifest.Id == "gmpdt-legacy-image-formats", "legacy listed");
        foreach (var id in new[] { "sgi", "sun", "xwd", "wbmp", "dcx", "avs", "mtv", "hrz" })
            Assert(reg.GetCodec(id) != null, id + " registered");
        Assert(reg.ReaderFor("image.sgi") == "sgi" && reg.ReaderFor("image.png") == null, "reader routing");
        Assert(reg.GetCodec("sgi").Descriptor.ExportExtensions.SequenceEqual(new[] { ".sgi" }), "sgi export ext");

        // Golden expectations recorded in expected.json (SGI sample colors are muted).
        using (var goldens = System.Text.Json.JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(_legacySamples, "expected.json"))))
        foreach (var (file, id) in new[]
        {
            ("quadrants.sgi", "sgi"), ("quadrants.ras", "sun"), ("quadrants.xwd", "xwd"),
            ("quadrants.avs", "avs"), ("quadrants.mtv", "mtv"), ("quadrants.dcx", "dcx"),
            ("quadrants.wbmp", "wbmp"), ("quadrants.hrz", "hrz"),
        })
        {
            var expected = goldens.RootElement.GetProperty(file);
            var img = reg.Decode(id, File.ReadAllBytes(Path.Combine(_legacySamples, file)));
            Assert(img.Width == expected.GetProperty("width").GetInt32()
                && img.Height == expected.GetProperty("height").GetInt32(), file + " size");
            var rgb = new byte[img.Width * img.Height * 3];
            for (int i = 0, o = 0; i < img.Rgba.Length; i += 4, o += 3)
            {
                rgb[o] = img.Rgba[i]; rgb[o + 1] = img.Rgba[i + 1]; rgb[o + 2] = img.Rgba[i + 2];
                Assert(img.Rgba[i + 3] == 255, file + " alpha opaque");
            }
            var hash = Convert.ToHexString(SHA256.HashData(rgb)).ToLowerInvariant();
            Assert(hash == expected.GetProperty("firstPageRGB8SHA256").GetString(), file + " golden RGB hash");
        }
        // (wbmp and hrz golden hashes were already verified in the loop above.)
    }

    private static void LegacyRoundTrips()
    {
        var reg = RegistryWith(TempRoot(), "gmpdt-legacy-image-formats.gmpdtcodecs");
        var image = Pattern(8, 6);
        AssertRoundTrip(reg, "sgi", image, image);
        AssertRoundTrip(reg, "avs", image, image);
        AssertRoundTrip(reg, "sun", image, ExpectedComposite(image));
        AssertRoundTrip(reg, "xwd", image, ExpectedComposite(image));
        AssertRoundTrip(reg, "mtv", image, ExpectedComposite(image));
        AssertRoundTrip(reg, "dcx", image, ExpectedComposite(image));
        // WBMP: threshold expected
        var wbBytes = EncodeViaHost(reg, "wbmp", image);
        var wbBack = reg.Decode("wbmp", wbBytes);
        for (int i = 0; i < wbBack.Rgba.Length; i += 4)
        {
            byte v = wbBack.Rgba[i];
            Assert(v is 0 or 255 && wbBack.Rgba[i + 1] == v && wbBack.Rgba[i + 2] == v && wbBack.Rgba[i + 3] == 255, "wbmp mono");
        }
        // HRZ requires exactly 256x240 and quantizes to 6 bits/channel.
        var threw = false;
        try { EncodeViaHost(reg, "hrz", Pattern(8, 6)); } catch (InvalidDataException) { threw = true; }
        Assert(threw, "hrz rejects 8x6");
        var big = Pattern(256, 240);
        var hrzBytes = EncodeViaHost(reg, "hrz", big);
        var hrzBack = reg.Decode("hrz", hrzBytes);
        var expected = ExpectedComposite(big);
        for (int i = 0; i < expected.Rgba.Length; i++)
            if (expected.Rgba[i] != 255)
                Assert(hrzBack.Rgba[i] == (byte)((expected.Rgba[i] >> 2) << 2), "hrz 6-bit quantization");
    }

    // ---------- modern ----------

    private static void ModernInstall()
    {
        var reg = RegistryWith(TempRoot(), "gmpdt-modern-image-formats.gmpdtcodecs");
        var ids = reg.List()[0].Manifest.Codecs.Select(c => c.Id).ToArray();
        Assert(ids.SequenceEqual(new[] { "qoi", "qoy", "jls", "jxl", "jxr", "jp2", "j2k", "bpg", "flif", "fuif", "jph", "heic", "avif" }), "modern ids");
        foreach (var id in ids) Assert(reg.GetCodec(id) != null, id + " registered");
        Assert(!reg.GetCodec("bpg").Descriptor.CanEncode && !reg.GetCodec("heic").Descriptor.CanEncode, "import-only codecs");
    }

    private static void ModernManaged()
    {
        var reg = RegistryWith(TempRoot(), "gmpdt-modern-image-formats.gmpdtcodecs");
        var image = Pattern(19, 17);
        AssertRoundTrip(reg, "qoi", image, image);
        var gray = Pattern(19, 17, gray: true);
        AssertRoundTrip(reg, "qoy", gray, gray);
        AssertRoundTrip(reg, "jls", image, ExpectedComposite(image));
        AssertRoundTrip(reg, "jxl", image, ExpectedComposite(image));
        AssertRoundTrip(reg, "jxr", image, image);
        AssertRoundTrip(reg, "jp2", image, ExpectedComposite(image));
        AssertRoundTrip(reg, "j2k", image, ExpectedComposite(image));
        foreach (var id in new[] { "qoi", "jls", "jp2", "j2k" })
        {
            var img = reg.Decode(id, File.ReadAllBytes(Path.Combine(_modernSamples, "reference." + id)));
            Assert(img.Width == 16 && img.Height == 12, id + " reference size");
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 16; x++)
                    AssertPixel(img, x, y, (byte)(x * 15), (byte)(y * 19), (byte)(x * 7 + y * 3));
        }
    }

    private static void ModernNative()
    {
        var reg = RegistryWith(TempRoot(), "gmpdt-modern-image-formats.gmpdtcodecs");
        var image = Pattern(17, 13);
        AssertRoundTrip(reg, "flif", image, image);
        AssertRoundTrip(reg, "fuif", image, image);
        Assert(!string.IsNullOrEmpty(_nativeFixtures), "native fixtures path required");
        var expected = new Dictionary<string, (int, int, string)>
        {
            ["bpg"] = (31, 32, "67310cccf0d0229e5b1399be7f281d6d954daf78fe9243fba68991ef084fb7d9"),
            ["jph"] = (20, 20, "3f08979d8b3a4700e4e34b057a9197287f98a5a3d7d37cc958f34843e25257ca"),
            ["heic"] = (451, 461, "fa39fa99180927646faac6b41063975c0b9958965873122e5140ae462009bdf5"),
            ["avif"] = (256, 256, "e88c5093c70b099586c5e89b34b01d735510f2e87e7ae3f0acb911a012ac0fc1"),
        };
        foreach (var (id, (w, h, hash)) in expected)
        {
            var img = reg.Decode(id, File.ReadAllBytes(Path.Combine(_nativeFixtures, "reference." + id)));
            Assert(img.Width == w && img.Height == h, $"{id} fixture size");
            var actual = Convert.ToHexString(SHA256.HashData(img.Rgba)).ToLowerInvariant();
            Assert(actual == hash, $"{id} fixture pixels {actual}");
        }
    }

    // ---------- sample third-party ----------

    private static void SamplePlugin()
    {
        var reg = RegistryWith(TempRoot(), "sample-xyz-codec.gmpdtcodecs");
        var image = Pattern(13, 9);
        var bytes = EncodeViaHost(reg, "example.xyz", image);
        var back = reg.Decode("example.xyz", bytes);
        var expected = ExpectedComposite(image);
        for (int i = 0; i < back.Rgba.Length; i += 4)
        {
            Assert(back.Rgba[i] == expected.Rgba[i] && back.Rgba[i + 1] == expected.Rgba[i]
                && back.Rgba[i + 2] == expected.Rgba[i] && back.Rgba[i + 3] == 255, "xyz gray pixels");
        }
    }

    // ---------- security / lifecycle ----------

    private static void SecurityRejections()
    {
        var src = Path.Combine(_packages, "gmpdt-legacy-image-formats.gmpdtcodecs");
        var entries = ReadZipEntries(src);
        string root = TempRoot();

        // Zip-slip entry
        var slip = CraftZip(root, "slip", entries.Select(kv => (kv.Key, kv.Value)), extra: new[] { ("../evil.dll", new byte[] { 1, 2, 3 }) });
        ExpectReject(root, slip, "zip-slip");

        // Hash mismatch (flip a byte in the entry assembly)
        var flipped = entries.ToDictionary(e => e.Key, e => e.Value.ToArray());
        flipped["Gmpdt.LegacyCodecs.dll"][100] ^= 0xFF;
        var badHash = CraftZip(root, "badhash", flipped.Select(kv => (kv.Key, kv.Value)).ToArray());
        ExpectReject(root, badHash, "hash mismatch");

        // Duplicate entry
        var dupPath = Path.Combine(root, "dup.gmpdtcodecs");
        Directory.CreateDirectory(root);
        using (var za = ZipFile.Open(dupPath, ZipArchiveMode.Create))
        {
            foreach (var e in entries) WriteEntry(za, e.Key, e.Value);
            WriteEntry(za, "Gmpdt.LegacyCodecs.dll", entries["Gmpdt.LegacyCodecs.dll"]);
        }
        ExpectReject(root, dupPath, "duplicate entry");

        // Incompatible codec API
        var apiEntries = entries.ToDictionary(e => e.Key, e => e.Value.ToArray());
        var manifest = Encoding.UTF8.GetString(apiEntries["manifest.json"]).Replace("\"codecApi\": \"1.0\"", "\"codecApi\": \"2.0\"");
        apiEntries["manifest.json"] = Encoding.UTF8.GetBytes(manifest);
        var badApi = CraftZip(root, "badapi", apiEntries.Select(kv => (kv.Key, kv.Value)).ToArray());
        ExpectReject(root, badApi, "incompatible API");
    }

    private static void ExpectReject(string root, string packagePath, string what)
    {
        var regRoot = Path.Combine(root, "reg-" + Guid.NewGuid().ToString("N"));
        var reg = new CodecPluginRegistry(regRoot);
        bool threw = false;
        try { reg.Install(packagePath); } catch (Exception) { threw = true; }
        Assert(threw, what + " must be rejected");
        Assert(reg.List().Length == 0, what + " must not install");
        Assert(!File.Exists(Path.Combine(Path.GetDirectoryName(regRoot)!, "evil.dll")), "no traversal write");
    }

    private static Dictionary<string, byte[]> ReadZipEntries(string path)
    {
        var map = new Dictionary<string, byte[]>();
        using var za = ZipFile.OpenRead(path);
        foreach (var e in za.Entries)
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            map[e.FullName] = ms.ToArray();
        }
        return map;
    }

    private static string CraftZip(string dir, string name, IEnumerable<(string, byte[])> entries,
        IEnumerable<(string, byte[])>? extra = null)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name + ".gmpdtcodecs");
        using var za = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (n, b) in entries) WriteEntry(za, n, b);
        if (extra != null) foreach (var (n, b) in extra) WriteEntry(za, n, b);
        return path;
    }

    private static void WriteEntry(ZipArchive za, string name, byte[] bytes)
    {
        var entry = za.CreateEntry(name, CompressionLevel.Optimal);
        using var s = entry.Open();
        s.Write(bytes, 0, bytes.Length);
    }

    private static void UpdateAndRemove()
    {
        string root = TempRoot();
        var reg = new CodecPluginRegistry(root);
        var src = Path.Combine(_packages, "gmpdt-legacy-image-formats.gmpdtcodecs");
        reg.Install(src);
        Assert(reg.List()[0].Manifest.Version == "2.0.0", "v2.0.0 installed");

        // Reinstall same version -> rejected
        bool threw = false;
        try { reg.Install(src); } catch (InvalidOperationException) { threw = true; }
        Assert(threw, "same-version reinstall rejected");

        // Update to 2.0.1 (repacked manifest version only; payload hashes unchanged)
        var entries = ReadZipEntries(src);
        entries["manifest.json"] = Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(entries["manifest.json"]).Replace("\"version\": \"2.0.0\"", "\"version\": \"2.0.1\""));
        var updated = CraftZip(root, "legacy201", entries.Select(kv => (kv.Key, kv.Value)).ToArray());
        reg.Install(updated);
        Assert(reg.List().Length == 1 && reg.List()[0].Manifest.Version == "2.0.1", "updated to 2.0.1");
        Assert(reg.GetCodec("sgi") != null, "codec works after update");

        // Downgrade back to 2.0.0 -> rejected
        threw = false;
        try { reg.Install(src); } catch (InvalidOperationException) { threw = true; }
        Assert(threw, "downgrade rejected");

        reg.Remove("gmpdt-legacy-image-formats");
        Assert(reg.List().Length == 0 && reg.ReaderFor("image.sgi") == null, "removed");
        Assert(!Directory.Exists(Path.Combine(root, "gmpdt-legacy-image-formats")), "plugin dir deleted");
    }

    private static void OldManifestRejected()
    {
        string dir = TempRoot();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "old.gmpdtcodecs");
        File.WriteAllText(path, "{\n  \"schemaVersion\": 1,\n  \"name\": \"Legacy Image Formats\",\n  \"codecs\": [\"sgi\"]\n}\n");
        var reg = new CodecPluginRegistry(Path.Combine(dir, "reg"));
        bool threw = false;
        try { reg.Install(path); } catch (Exception) { threw = true; }
        Assert(threw, "manifest-only package must be rejected");
        Assert(reg.List().Length == 0, "nothing installed");
    }

    // ---------- worker isolation ----------

    private static void WorkerIsolation()
    {
        string root = TempRoot();
        var reg = new CodecPluginRegistry(root) { WorkerTimeoutMs = 4000 };
        reg.Install(Path.Combine(_packages, "misbehaving-test-codecs.gmpdtcodecs"));
        string level = reg.SandboxLevelFor("misbehaving-test-codecs");
        Console.WriteLine($"  sandbox level: {level}");
        Console.WriteLine($"  sandbox status: {reg.SandboxStatusFor("misbehaving-test-codecs")}");

        // Plant a marker the fs codec tries to read, and clean the evil target.
        var marker = Path.Combine(Path.GetTempPath(), "gmpdt-secret-marker.txt");
        var evil = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "gmpdt-evil.txt");
        File.WriteAllText(marker, "secret");
        if (File.Exists(evil)) File.Delete(evil);
        try
        {
            var img = reg.Decode("test.fs", new byte[] { 1 });
            Console.WriteLine($"  fs result: outsideWrite={img.Rgba[0] == 255} sandboxWrite={img.Rgba[1] == 255} markerRead={img.Rgba[2] == 255} level={level}");
            Assert(img.Rgba[1] == 255, "sandbox directory write should succeed");
            if (level.Contains("low-integrity") || level.Contains("appcontainer"))
            {
                Assert(img.Rgba[0] == 0, "write to user profile must be denied by OS integrity policy");
                Assert(!File.Exists(evil), "evil file must not exist outside sandbox");
            }
            else
            {
                Console.WriteLine("  NOTE: sandbox level does not deny profile writes on this host; see limitation report");
            }
        }
        finally
        {
            try { File.Delete(marker); } catch { }
            try { if (File.Exists(evil)) File.Delete(evil); } catch { }
        }

        // Network probe: report outcome; assert blocked only if AppContainer-level.
        var net = reg.Decode("test.net", new byte[] { 1 });
        bool reached = net.Rgba[1] == 255 && net.Rgba[0] == 0;
        Console.WriteLine($"  network probe: reached={reached} level={level}");
        if (level.Contains("appcontainer"))
            Assert(!reached, "network access must be blocked in AppContainer");

        // Crash: host survives and the worker recovers.
        bool crashed = false;
        try { reg.Decode("test.crash", new byte[] { 1 }); } catch (Exception) { crashed = true; }
        Assert(crashed, "crash codec should surface an error");
        var ok = reg.Decode("test.ok", new byte[] { 1 });
        Assert(ok.Rgba[0] == 255 && ok.Rgba[1] == 0, "worker recovers after crash");

        // Infinite loop: host timeout kills the worker; recovery works.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool timedOut = false;
        try { reg.Decode("test.loop", new byte[] { 1 }); } catch (Exception) { timedOut = true; }
        sw.Stop();
        Console.WriteLine($"  loop timeout after {sw.ElapsedMilliseconds} ms");
        Assert(timedOut && sw.Elapsed < TimeSpan.FromSeconds(20), "loop must be timed out by host");
        ok = reg.Decode("test.ok", new byte[] { 1 });
        Assert(ok.Rgba[0] == 255, "worker recovers after timeout kill");

        // Memory hog: job memory limit / OOM must not take the host down.
        bool hogFailed = false;
        try { reg.Decode("test.memhog", new byte[] { 1 }); } catch (Exception) { hogFailed = true; }
        Assert(hogFailed, "memory hog must fail");
        ok = reg.Decode("test.ok", new byte[] { 1 });
        Assert(ok.Rgba[0] == 255, "worker recovers after memory hog");

        // IPC timing (informational; generous bound).
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 50; i++) reg.Decode("test.ok", new byte[] { 1 });
        timer.Stop();
        Console.WriteLine($"  IPC decode 1x1 avg: {timer.Elapsed.TotalMilliseconds / 50.0:F2} ms/op");
        Assert(timer.Elapsed.TotalMilliseconds / 50.0 < 500, "IPC overhead must stay sane");

        // Removal terminates the worker and frees the package directory.
        reg.Remove("misbehaving-test-codecs");
        Assert(reg.GetCodec("test.ok") == null, "codec gone after removal");
    }

    private static void ExtensionPriority()
    {
        var reg = new CodecPluginRegistry(TempRoot());
        reg.Install(Path.Combine(_packages, "sample-xyz-codec.gmpdtcodecs"));
        reg.Install(Path.Combine(_packages, "misbehaving-test-codecs.gmpdtcodecs"));
        Assert(reg.ReaderFor("image.xyz") == "test.xyzcontender",
            $"highest priority codec should win, got {reg.ReaderFor("image.xyz")}");
        var all = reg.CodecsForExtension(".xyz");
        Assert(all.Length == 2 && all[0].Descriptor.Id == "test.xyzcontender" && all[1].Descriptor.Id == "example.xyz",
            "CodecsForExtension ordering");
    }

    // ---------- migration ----------

    private static void LegacyMigration()
    {
        string dir = TempRoot();
        var oldRoot = Path.Combine(dir, "ImageCodecPacks");
        Directory.CreateDirectory(oldRoot);
        var oldFile = Path.Combine(oldRoot, "legacy-image-formats.gmpdtcodecs");
        File.WriteAllText(oldFile,
            "{\"schemaVersion\":1,\"name\":\"Legacy Image Formats\",\"codecs\":[\"sgi\",\"sun\",\"xwd\",\"wbmp\",\"dcx\",\"avs\",\"mtv\",\"hrz\"]}");
        var detected = CodecPluginRegistry.DetectLegacyManifests(oldRoot);
        Assert(detected.Length == 1 && detected[0].Name == "Legacy Image Formats", "legacy manifest detected");

        var reg = new CodecPluginRegistry(Path.Combine(dir, "plugins"));
        // Failed migration (not a zip) leaves the old file intact.
        var badPath = Path.Combine(dir, "bad.gmpdtcodecs");
        File.WriteAllText(badPath, "not a zip");
        bool threw = false;
        try { reg.MigrateLegacyManifest(detected[0], badPath); } catch (Exception) { threw = true; }
        Assert(threw && File.Exists(oldFile), "failed migration keeps legacy file");

        // Replacement that does not cover the detected codecs keeps the old file.
        var samplePath = Path.Combine(_packages, "sample-xyz-codec.gmpdtcodecs");
        threw = false;
        try { reg.MigrateLegacyManifest(detected[0], samplePath); } catch (InvalidOperationException) { threw = true; }
        Assert(threw && File.Exists(oldFile), "non-covering replacement keeps legacy file");

        // Successful migration installs the modular package and removes the old manifest.
        var installed = reg.MigrateLegacyManifest(detected[0], Path.Combine(_packages, "gmpdt-legacy-image-formats.gmpdtcodecs"));
        Assert(installed.Manifest.Id == "gmpdt-legacy-image-formats", "migrated package");
        Assert(!File.Exists(oldFile), "legacy manifest removed after migration");
        Assert(reg.GetCodec("sgi") != null, "codec available after migration");
    }

    private static void MinVersionEnforced()
    {
        var src = Path.Combine(_packages, "gmpdt-legacy-image-formats.gmpdtcodecs");
        var entries = ReadZipEntries(src);
        var manifest = Encoding.UTF8.GetString(entries["manifest.json"])
            .Replace("\"minGmpdtVersion\": \"2.0.0\"", "\"minGmpdtVersion\": \"99.0.0\"");
        Assert(manifest.Contains("99.0.0"), "manifest rewritten");
        entries["manifest.json"] = Encoding.UTF8.GetBytes(manifest);
        var path = CraftZip(TempRoot(), "future", entries.Select(kv => (kv.Key, kv.Value)).ToArray());
        var reg = new CodecPluginRegistry(TempRoot());
        try
        {
            reg.Install(path);
            Assert(false, "future package must be rejected");
        }
        catch (InvalidDataException ex)
        {
            Assert(ex.Message.Contains("requires GMPDT 99.0.0"), "specific compatibility error, got: " + ex.Message);
        }
    }

    // ---------- harness ----------

    private static void Check(string name, Action body)
    {
        try { body(); _passed++; Console.WriteLine($"PASS {name}"); }
        catch (Exception ex) { _failed++; Console.WriteLine($"FAIL {name}:\n{ex}"); }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("assert: " + message);
    }
}
