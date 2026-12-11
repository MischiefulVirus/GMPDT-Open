// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AnimationVideoExportTests : IDisposable
{
    private readonly DirectoryInfo tmp = Directory.CreateTempSubdirectory("gmpdt-video-test-");
    private string FileAt(string name) => Path.Combine(tmp.FullName, name);
    public void Dispose() => tmp.Delete(true);

    [Fact]
    public void EncoderUsesLocalArgumentsAndAnIndependentTimedSnapshot()
    {
        using var timeline = new AnimationTimeline();
        using var img = Px.Make(17, 15);
        img.SetPixel(2, 3, SD.Color.Red);
        timeline.Add(img, 43);
        using var copy = AnimationVideoExporter.Capture(timeline);
        timeline[0].Image.SetPixel(2, 3, SD.Color.Blue);
        timeline.SetDelay(0, 99);
        Assert.Equal(SD.Color.Red.ToArgb(), copy[0].Image.GetPixel(2, 3).ToArgb());
        Assert.Equal(43, copy[0].Delay);
        var audio = FileAt("audio spaces & dollars $.wav");
        var psi = AnimationVideoExporter.StartInfo("ffmpeg", FileAt("input.apng"), FileAt("out.tmp"),
            audio, AnimationVideoFormat.WebM, 43);
        Assert.False(psi.UseShellExecute);
        Assert.Contains(audio, psi.ArgumentList);
        Assert.Contains("libvpx-vp9", psi.ArgumentList);
        Assert.Contains("libopus", psi.ArgumentList);
        Assert.Contains("0.043", psi.ArgumentList);
        Assert.DoesNotContain("-shortest", psi.ArgumentList);
        Assert.Throws<ArgumentException>(() => AnimationVideoExporter.AudioDemuxer("playlist.m3u8"));
    }

    [Fact]
    public async Task PreCancelledOrUnavailableExporterPreservesExistingDestination()
    {
        using var timeline = new AnimationTimeline();
        using var img = Px.Make(2, 2);
        timeline.Add(img, 100);
        var original = new byte[] { 2, 4, 8, 16 };
        string dest = FileAt("existing.mp4");
        File.WriteAllBytes(dest, original);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AnimationVideoExporter.EncodeAsync(dest,
            timeline, null, null, AnimationVideoFormat.Mp4, new CancellationToken(true)));
        Assert.Equal(original, File.ReadAllBytes(dest));
        var exception = await Assert.ThrowsAsync<FileNotFoundException>(() => AnimationVideoExporter.EncodeAsync(dest,
            timeline, null, null, AnimationVideoFormat.Mp4));
        Assert.Contains("FFmpeg", exception.Message);
        Assert.Equal(original, File.ReadAllBytes(dest));
    }

    [AvaloniaFact]
    public async Task TimelineExportsRealTimedMp4WithAudioAndSilentWebmWhenLocalEncodersAreInstalled()
    {
        var ffprobe = AnimationVideoExporter.FindTool("ffprobe");
        Assert.SkipWhen(ffprobe == null || AnimationVideoExporter.FindTool("ffmpeg") == null,
            "Optional local FFmpeg and ffprobe are not installed.");
        var window = new MainWindow();
        window.Show();
        var model = window.AnimationFrames;
        try
        {
            using var frame = Px.Make(17, 15);
            foreach (var pair in new[] { (SD.Color.Red, 73), (SD.Color.Green, 257), (SD.Color.Blue, 118) })
            {
                using (var g = SD.Graphics.FromImage(frame)) g.Clear(pair.Item1);
                model.Add(frame, pair.Item2);
            }
            window.ShowAnimationTimeline();
            var timeline = Assert.IsType<AnimationTimelineWindow>(Assert.Single(window.OwnedWindows));
            var launch = timeline.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Export video..."));
            launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.IsType<AnimationVideoExportWindow>(Assert.Single(timeline.OwnedWindows));
            try
            {
                var wave = FileAt("voice & score.wav");
                WriteShortWave(wave);
                foreach (bool mp4 in new[] { true, false })
                {
                    string dest = FileAt(mp4 ? "scene.mp4" : "scene.webm");
                    dialog.Format.SelectedIndex = mp4 ? 0 : 1;
                    dialog.Audio.Text = mp4 ? wave : "";
                    Assert.True(await dialog.ExportToAsync(dest), dialog.ExportStatus);
                    using var report = await ProbeAsync(ffprobe, dest, "-show_streams", "-show_format");
                    var streams = report.RootElement.GetProperty("streams").EnumerateArray().ToList();
                    var video = Assert.Single(streams.Where(s => s.GetProperty("codec_type").GetString() == "video"));
                    Assert.Equal(mp4 ? "h264" : "vp9", video.GetProperty("codec_name").GetString());
                    Assert.Equal(18, video.GetProperty("width").GetInt32());
                    Assert.Equal(16, video.GetProperty("height").GetInt32());
                    var sound = streams.Where(s => s.GetProperty("codec_type").GetString() == "audio").ToList();
                    if (mp4) Assert.Equal("aac", Assert.Single(sound).GetProperty("codec_name").GetString());
                    else Assert.Empty(sound);
                    double total = Seconds(report.RootElement.GetProperty("format"), "duration");
                    // Our 50ms soundtrack must not truncate the 448ms visual.
                    Assert.InRange(total, .438, .475);
                    using var times = await ProbeAsync(ffprobe, dest, "-select_streams", "v:0", "-show_entries", "packet=pts_time");
                    var pts = times.RootElement.GetProperty("packets").EnumerateArray()
                        .Select(p => Seconds(p, "pts_time")).Order().ToArray();
                    Assert.Equal(3, pts.Length);
                    Assert.InRange(pts[1] - pts[0], .072, .074);
                    Assert.InRange(pts[2] - pts[1], .256, .258);
                }

                // Failure after FFmpeg has started must preserve the existing output too.
                var kept = FileAt("existing.mp4");
                File.WriteAllText(kept, "keep previous cut");
                var bad = FileAt("broken.wav");
                File.WriteAllText(bad, "not a wav file");
                dialog.Format.SelectedIndex = 0;
                dialog.Audio.Text = bad;
                Assert.False(await dialog.ExportToAsync(kept));
                Assert.Equal("keep previous cut", File.ReadAllText(kept));
                Assert.Empty(Directory.GetFiles(tmp.FullName, ".gmpdt-video-*"));
            }
            finally { dialog.Close(); }
        }
        finally { model.MarkSaved(); window.Close(); Dispatcher.UIThread.RunJobs(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DestinationPickerKeepsTheChosenFormatAndDoesNotExportAfterClose(bool close)
    {
        var ffprobe = AnimationVideoExporter.FindTool("ffprobe");
        Assert.SkipWhen(ffprobe == null || AnimationVideoExporter.FindTool("ffmpeg") == null,
            "Optional local FFmpeg and ffprobe are not installed.");
        using var timeline = new AnimationTimeline();
        using var frame = Px.Make(16, 16);
        frame.SetPixel(3, 3, SD.Color.Red);
        timeline.Add(frame, 100);
        frame.SetPixel(3, 3, SD.Color.Blue);
        timeline.Add(frame, 120);
        var dialog = new AnimationVideoExportWindow(() => AnimationVideoExporter.Capture(timeline));
        dialog.Show();
        try
        {
            string dest = FileAt("scene.mp4");
            var picked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            string extension = null;
            var export = dialog.ChooseDestinationAsync(options =>
            {
                extension = options.DefaultExtension;
                return picked.Task;
            });
            Assert.Equal("mp4", extension);
            Assert.False(export.IsCompleted);
            if (!close) dialog.Format.SelectedIndex = 1; // Change format while the picker is outstanding.
            if (close) dialog.Close();
            picked.SetResult(dest);
            await export;

            if (close)
            {
                Assert.False(File.Exists(dest));
                return;
            }

            Assert.True(File.Exists(dest), dialog.ExportStatus);
            using var report = await ProbeAsync(ffprobe, dest, "-select_streams", "v:0", "-show_streams");
            var stream = Assert.Single(report.RootElement.GetProperty("streams").EnumerateArray());
            Assert.Equal("h264", stream.GetProperty("codec_name").GetString());
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }

    private static double Seconds(JsonElement node, string key) =>
        double.Parse(node.GetProperty(key).GetString()!, CultureInfo.InvariantCulture);

    private static async Task<JsonDocument> ProbeAsync(string binary, string path, params string[] args)
    {
        var info = new ProcessStartInfo(binary) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-v", "error" }.Concat(args).Concat(new[] { "-of", "json", path }))
            info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
        return JsonDocument.Parse(await stdout);
    }

    private static void WriteShortWave(string path)
    {
        // 400 mono 16-bit samples at 8 kHz (50 ms).
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8); writer.Write(36 + 800); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(8000); writer.Write(16000);
        writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8); writer.Write(800);
        for (int i = 0; i < 400; i++) writer.Write((short)((i % 16 < 8 ? 1 : -1) * 1000));
    }
}
