// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone;

internal enum AnimationVideoFormat { Mp4, WebM }

/// <summary>The encoder is a user-installed local tool; nothing is downloaded or bundled.</summary>
internal static partial class AnimationVideoExporter
{
    // Matte hidden RGB against black before removing alpha. Pad, never stretch or crop, an odd edge.
    private const string VideoFilter = "format=gbrap,premultiply=inplace=1:planes=7,format=gbrp," +
        "pad=ceil(iw/2)*2:ceil(ih/2)*2:0:0:color=black,setsar=1,format=yuv420p";

    internal static string FindTool(string name) => FindTools(name).FirstOrDefault();

    private static List<string> FindTools(string name)
    {
        var results = new List<string>();
        if (name is not ("ffmpeg" or "ffprobe")) return results;
        string binary = OperatingSystem.IsWindows() ? name + ".exe" : name;
        var cwd = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.CurrentDirectory));
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string folder = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(folder)) continue;
            try
            {
                folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (string.Equals(folder, cwd, cmp)) continue; // Never auto-launch a helper from the open project.
                string path = Path.Combine(folder, binary);
                if (File.Exists(path) && (!OperatingSystem.IsWindows() || !path.StartsWith(@"\\", StringComparison.Ordinal)))
                    results.Add(path);
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
        return results;
    }

    internal static string AudioDemuxer(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".wav" => "wav", ".flac" => "flac", ".mp3" => "mp3",
        ".ogg" or ".opus" => "ogg", ".m4a" => "mov", ".aac" => "aac",
        _ => throw new ArgumentException("Choose a WAV, FLAC, MP3, Ogg, Opus, M4A or AAC audio file.")
    };

    internal static string Extension(AnimationVideoFormat format) => format switch
    {
        AnimationVideoFormat.Mp4 => "mp4", AnimationVideoFormat.WebM => "webm",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    // Hold independent pixels while the editor remains free to change or close its source documents.
    internal static AnimationTimeline Capture(AnimationTimeline source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Count == 0) throw new InvalidOperationException("Create at least one animation frame.");
        var copy = new AnimationTimeline();
        try
        {
            for (int i = 0; i < source.Count; i++) copy.Add(source[i].Image, source[i].Delay);
            return copy;
        }
        catch { copy.Dispose(); throw; }
    }

    internal static ProcessStartInfo StartInfo(string executable, string animation, string staged, string audio,
        AnimationVideoFormat format, int durationMs)
    {
        if (durationMs <= 0) throw new ArgumentOutOfRangeException(nameof(durationMs));
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(animation)
        };
        void Args(params string[] args) { foreach (string arg in args) info.ArgumentList.Add(arg); }
        Args("-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-protocol_whitelist", "file",
            "-f", "apng", "-ignore_loop", "1", "-i", animation);
        string seconds = (durationMs / 1000m).ToString("0.###", CultureInfo.InvariantCulture);
        if (audio != null)
        {
            Args("-protocol_whitelist", "file", "-f", AudioDemuxer(audio), "-i", audio);
        }
        Args("-map", "0:v:0");
        if (audio != null)
            Args("-map", "1:a:0", "-af", "apad=whole_dur=" + seconds, "-ar", "48000", "-ac", "2",
                "-c:a", format == AnimationVideoFormat.Mp4 ? "aac" : "libopus", "-b:a", "128k");
        else Args("-an");
        Args("-map_metadata", "-1", "-map_chapters", "-1", "-vf", VideoFilter,
            "-fps_mode:v", "vfr", "-enc_time_base:v", "1:1000", "-threads:v", "4");
        if (format == AnimationVideoFormat.Mp4)
            Args("-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-movflags", "+faststart");
        else if (format == AnimationVideoFormat.WebM)
            Args("-c:v", "libvpx-vp9", "-deadline", "good", "-cpu-used", "4", "-crf", "28", "-b:v", "0");
        Args("-t", seconds, "-f", Extension(format), staged);
        return info;
    }

    // Call on a worker with an owned snapshot. Do not use project data as executable names or options.
    internal static async Task EncodeAsync(string destination, AnimationTimeline snapshot, string executable,
        string audio, AnimationVideoFormat format, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        token.ThrowIfCancellationRequested();
        if (snapshot.Count == 0) throw new InvalidOperationException("Create at least one animation frame.");
        if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable) || !File.Exists(executable))
            throw new FileNotFoundException("FFmpeg was not found. Install it on PATH, or choose its executable in the export window.");
        string full = Path.GetFullPath(destination);
        if (!string.Equals(Path.GetExtension(full), "." + Extension(format), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a ." + Extension(format) + " filename for this format.");
        if (!string.IsNullOrWhiteSpace(audio))
        {
            if (!Path.IsPathFullyQualified(audio) || !File.Exists(audio)) throw new FileNotFoundException("Audio file was not found.", audio);
            audio = Path.GetFullPath(audio);
            if (OperatingSystem.IsWindows() && audio.StartsWith(@"\\", StringComparison.Ordinal))
                throw new ArgumentException("Choose an audio file on a local drive.");
            _ = AudioDemuxer(audio);
        }
        else audio = null;
        int durationMs = 0;
        for (int i = 0; i < snapshot.Count; i++) durationMs = checked(durationMs + snapshot[i].Delay);
        string staged = Path.Combine(Path.GetDirectoryName(full)!, ".gmpdt-video-" + Guid.NewGuid().ToString("N") + ".tmp");
        var work = Directory.CreateTempSubdirectory("gmpdt-video-");
        string apng = Path.Combine(work.FullName, "frames.apng");
        try
        {
            AnimationTimeline.ExportApng(apng, snapshot, token);
            token.ThrowIfCancellationRequested();
            using var process = Process.Start(StartInfo(executable, apng, staged, audio, format, durationMs))
                ?? throw new IOException("FFmpeg did not start.");
            var errors = ReadTail(process.StandardError, 2048);
            try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                await process.WaitForExitAsync().ConfigureAwait(false);
                await errors.ConfigureAwait(false);
                throw;
            }
            string detail = (await errors.ConfigureAwait(false)).Trim();
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || !File.Exists(staged) || new FileInfo(staged).Length == 0)
                throw new IOException("FFmpeg could not encode the video. " +
                    (detail.Length > 0 ? detail : "Check that your FFmpeg build includes the selected encoders."));
            File.Move(staged, full, overwrite: true);
        }
        finally
        {
            TryDelete(staged);
            TryDelete(apng);
            try { work.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<string> ReadTail(StreamReader reader, int capacity)
    {
        var tail = new StringBuilder(2100);
        var buffer = new char[1024];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) != 0)
        {
            tail.Append(buffer, 0, count);
            if (tail.Length > capacity) tail.Remove(0, tail.Length - capacity);
        }
        return tail.ToString();
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
