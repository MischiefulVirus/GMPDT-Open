// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone;

internal static partial class AnimationVideoExporter
{
    // A minimal FFmpeg supplied by another program can shadow a full installation on PATH.
    internal static async Task<string> FindEncoderAsync(AnimationVideoFormat format, bool withAudio,
        string explicitPath = null, CancellationToken token = default)
    {
        IEnumerable<string> candidates = explicitPath == null ? FindTools("ffmpeg") : new[] { explicitPath };
        foreach (var path in candidates.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = OperatingSystem.IsWindows() ? Environment.SystemDirectory : "/" };
            foreach (string arg in new[] { "-nostdin", "-hide_banner", "-encoders" }) info.ArgumentList.Add(arg);
            try
            {
                using var p = Process.Start(info);
                if (p == null) continue;
                var stdout = ReadTail(p.StandardOutput, 128 * 1024);
                var stderr = ReadTail(p.StandardError, 2048);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                try { await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                    await p.WaitForExitAsync().ConfigureAwait(false);
                    await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    continue;
                }
                await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
                if (p.ExitCode == 0 && HasEncoders(await stdout.ConfigureAwait(false), format, withAudio)) return path;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    internal static bool HasEncoders(string listing, AnimationVideoFormat format, bool withAudio)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in listing.Split('\n'))
        {
            var fields = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 2 && fields[0].Length == 6 && (fields[0][0] == 'V' || fields[0][0] == 'A'))
                names.Add(fields[1]);
        }
        return names.Contains(format == AnimationVideoFormat.Mp4 ? "libx264" : "libvpx-vp9") &&
            (!withAudio || names.Contains(format == AnimationVideoFormat.Mp4 ? "aac" : "libopus"));
    }
}
