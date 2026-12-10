// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Gmpdt.Codecs;

namespace PaintClone;

internal sealed record WorkerCodecInfo(
    string Id, string DisplayName, string[] Extensions, string[] ExportExtensions,
    bool CanDecode, bool CanEncode, string Alpha, string ConversionNote);

/// <summary>
/// Out-of-process codec worker client. One worker process per plugin
/// package, reused across calls (single in-flight request at a time).
/// Plugin code never runs in the GMPDT process — including during install
/// load-testing and descriptor validation, which go through the "list" op.
///
/// Windows: the worker is launched under a Job Object (kill-on-close,
/// active-process and job-memory limits) with a restricted low-integrity
/// token when available, scrubbed environment and a sandbox working
/// directory. Low integrity denies writes to medium-integrity locations
/// (e.g. the user profile) but does not by itself block reads of
/// world-readable files or network egress. Linux: launched via prlimit
/// (CPU/file limits) when present. See docs/CODEC-IPC.md for the exact
/// per-platform guarantee matrix — this is process isolation with OS
/// resource limits, not a complete sandbox.
/// On any launch failure the client falls back to a plain (still
/// out-of-process) worker and records a warning; it never falls back to
/// executing plugin code in this process.
/// </summary>
internal sealed class CodecWorkerClient : IDisposable
{
    private readonly InstalledCodecPackage _package;
    private readonly string _workerExe;
    private readonly int _timeoutMs;
    private readonly int _memoryLimitMb;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private Stream? _stdin;
    private Stream? _stderrCopy;
    private FileStream? _stderrLog;
    private SafeJobHandle? _job;
    private string? _sandboxDir;
    private string _lastStderr = "";
    private bool _disposed;

    internal CodecWorkerClient(InstalledCodecPackage package, string workerExe, int timeoutMs, int memoryLimitMb)
    {
        _package = package;
        _workerExe = workerExe;
        _timeoutMs = timeoutMs;
        _memoryLimitMb = memoryLimitMb;
    }

    /// <summary>Enforcement actually in effect for the running worker ("low-integrity+job", "job-object", "prlimit", "process-only").</summary>
    internal string SandboxLevel { get; private set; } = "not-started";
    internal string? SandboxWarning { get; private set; }
    internal int WorkerPid => _process?.Id ?? 0;

    internal WorkerCodecInfo[] ListCodecs()
    {
        var (header, _) = Call("list", new JsonObject());
        return ParseCodecList(header);
    }

    internal void Ping()
    {
        var (header, _) = Call("ping", new JsonObject());
        if (header["op"]?.GetValue<string>() != "pong")
            throw new InvalidDataException("Codec worker ping failed.");
    }

    internal void ValidateSize(string codecId, int width, int height)
    {
        Call("validate", new JsonObject
        {
            ["codec"] = codecId, ["width"] = width, ["height"] = height,
        }.ConcatLimits());
    }

    internal CodecImage Decode(string codecId, ReadOnlyMemory<byte> data, CodecLimits limits)
    {
        var (header, payload) = Call("decode", new JsonObject { ["codec"] = codecId }.ConcatLimits(limits), data);
        int w = header["width"]?.GetValue<int>() ?? throw new InvalidDataException("Worker decode response missing width.");
        int h = header["height"]?.GetValue<int>() ?? throw new InvalidDataException("Worker decode response missing height.");
        return new CodecImage(w, h, payload, limits);
    }

    internal byte[] Encode(string codecId, CodecImage image, CodecLimits limits)
    {
        var (header, payload) = Call("encode", new JsonObject
        {
            ["codec"] = codecId, ["width"] = image.Width, ["height"] = image.Height,
        }.ConcatLimits(limits), image.Rgba);
        if (header["op"]?.GetValue<string>() != "bytes")
            throw WorkerError(header);
        return payload;
    }

    private static Exception WorkerError(JsonObject header) =>
        new InvalidDataException($"Codec worker error {header["errorType"]?.GetValue<string>()}: {header["message"]?.GetValue<string>()}");

    private static WorkerCodecInfo[] ParseCodecList(JsonObject header)
    {
        if (header["op"]?.GetValue<string>() != "codecs")
            throw WorkerError(header);
        var result = new List<WorkerCodecInfo>();
        if (header["codecs"] is JsonArray arr)
            foreach (var node in arr)
            {
                var o = node.AsObject();
                string[] Strings(string key) => o[key] is JsonArray a
                    ? a.Select(n => n!.GetValue<string>()).ToArray() : Array.Empty<string>();
                result.Add(new WorkerCodecInfo(
                    o["id"]!.GetValue<string>(), o["displayName"]!.GetValue<string>(),
                    Strings("extensions"), Strings("exportExtensions"),
                    o["canDecode"]!.GetValue<bool>(), o["canEncode"]!.GetValue<bool>(),
                    o["alpha"]!.GetValue<string>(), o["conversionNote"]?.GetValue<string>() ?? ""));
            }
        return result.ToArray();
    }

    private (JsonObject Header, byte[] Payload) Call(string op, JsonObject header, ReadOnlyMemory<byte> payload = default)
    {
        _gate.Wait();
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    return CallOnce(op, header, payload);
                }
                catch (Exception ex) when (attempt == 0 && IsWorkerDeath(ex))
                {
                    KillWorker();
                    // One retry on a fresh worker: decode/encode/list/ping are
                    // pure with respect to host state (effects confined to the
                    // sandbox), so retrying after a crash is safe.
                    _lastStderr = ReadStderrTail();
                    continue;
                }
            }
            throw new InvalidOperationException("unreachable");
        }
        finally { _gate.Release(); }
    }

    private static bool IsWorkerDeath(Exception ex)
    {
        // Timeouts are not retried: a hanging codec would hang the fresh
        // worker too. Death (EOF/broken pipe) is retried once.
        if (ex is EndOfStreamException or IOException) return true;
        if (ex is InvalidOperationException ioe)
            return ioe.Message.Contains("worker", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private (JsonObject, byte[]) CallOnce(string op, JsonObject header, ReadOnlyMemory<byte> payload)
    {
        EnsureStarted();
        header["op"] = op;
        header["protocol"] = CodecIpc.ProtocolVersion;
        using var deadline = new CancellationTokenSource(_timeoutMs);
        var task = RoundTripAsync(header, payload, deadline.Token);
        try
        {
            var (headerJson, responsePayload) = task.GetAwaiter().GetResult();
            var obj = JsonNode.Parse(headerJson) as JsonObject ?? new JsonObject();
            if (obj["op"]?.GetValue<string>() == "error")
                throw WorkerError(obj);
            return (obj, responsePayload);
        }
        catch (OperationCanceledException)
        {
            KillWorker();
            throw new TimeoutException($"Codec worker operation '{op}' exceeded {_timeoutMs} ms and was terminated.");
        }
        catch (Exception ex) when (IsWorkerDeathLike(ex))
        {
            KillWorker();
            throw new IOException($"Codec worker died during '{op}': {ex.Message}", ex);
        }
    }

    private static bool IsWorkerDeathLike(Exception ex)
    {
        if (ex is EndOfStreamException or IOException) return true;
        if (ex is InvalidDataException ide)
            return ide.Message.Contains("pipe", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private async Task<(string, byte[])> RoundTripAsync(JsonObject header, ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        await CodecIpc.WriteMessageAsync(_stdin!, header.ToJsonString(), payload, token).ConfigureAwait(false);
        return await CodecIpc.ReadMessageAsync(_stdout, token).ConfigureAwait(false);
    }

    private Stream? _stdout;

    private void EnsureStarted()
    {
        if (_process != null && !_process.HasExited && _stdin != null && _stdout != null) return;
        KillWorker();
        StartWorker();
    }

    private void StartWorker()
    {
        if (!File.Exists(_workerExe))
            throw new InvalidOperationException(
                $"Codec worker executable is missing ('{_workerExe}'). Reinstall GMPDT; codec execution is out-of-process only and will not fall back to in-process loading.");
        _sandboxDir = Path.Combine(Path.GetTempPath(), "gmpdt-codec-sandbox", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandboxDir);
        var stderrLogPath = Path.Combine(_sandboxDir, "worker-stderr.log");
        string rid = CodecPackageIO.HostRid;
        var arguments = new List<string>
        {
            "--plugin-dir", _package.Directory,
            "--sandbox-dir", _sandboxDir,
            "--rid", rid,
            "--entry", _package.Manifest.EntryAssembly,
            "--stderr-log", stderrLogPath,
        };

        if (OperatingSystem.IsWindows())
            StartWindows(arguments);
        else
            StartUnix(arguments, rid);
    }

    private Dictionary<string, string> ScrubbedEnvironment()
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "SystemRoot", "WINDIR", "DOTNET_ROOT", "HOME" })
            if (Environment.GetEnvironmentVariable(key) is { Length: > 0 } v) env[key] = v;
        env["TEMP"] = _sandboxDir!;
        env["TMP"] = _sandboxDir!;
        env["PATH"] = Path.GetDirectoryName(_workerExe) + Path.PathSeparator + @"C:\Windows\System32" + Path.PathSeparator + @"C:\Windows";
        if (OperatingSystem.IsWindows()) env.Remove("HOME");
        env.Remove("LIBHEIF_PLUGIN_PATH");
        return env;
    }

    // ---------------- Windows launch (Job Object + low-integrity token) ----------------

    private void StartWindows(List<string> arguments)
    {
        string stderrLogPath = Path.Combine(_sandboxDir!, "worker-stderr.log");
        try
        {
            _job = WinJob.Create(_memoryLimitMb);
            bool launched = WinLaunch.TryStartLowIntegrity(_workerExe, arguments, _sandboxDir!, ScrubbedEnvironment(), stderrLogPath,
                out _stdin, out _stdout, out var process, out string error);
            if (launched)
            {
                _process = process;
                WinJob.Assign(_job, (int)process.Id);
                SandboxLevel = "low-integrity+job";
                SandboxWarning = null;
                return;
            }
            SandboxWarning = "Low-integrity launch unavailable (" + error + "); worker runs out-of-process under a Job Object only.";
        }
        catch (Exception ex)
        {
            SandboxWarning = "Sandboxed launch unavailable (" + ex.Message + "); worker runs out-of-process without a Job Object.";
            try { _job?.Dispose(); } catch { }
            _job = null;
        }
        // Fallback: ordinary out-of-process launch (still not in-process code).
        var psi = new ProcessStartInfo(_workerExe)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _sandboxDir,
            CreateNoWindow = true,
        };
        foreach (var kv in ScrubbedEnvironment()) psi.Environment[kv.Key] = kv.Value;
        psi.Environment.Remove("LIBHEIF_PLUGIN_PATH");
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        _process = Process.Start(psi) ?? throw new InvalidOperationException("Codec worker could not start.");
        _stdin = _process.StandardInput.BaseStream;
        _stdout = _process.StandardOutput.BaseStream;
        if (_job != null)
        {
            try { WinJob.Assign(_job, _process.Id); SandboxLevel = "job-object"; }
            catch { SandboxLevel = "process-only"; }
        }
        else SandboxLevel = "process-only";
        _stderrCopy = _process.StandardError.BaseStream;
        _stderrLog = new FileStream(stderrLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        _ = _stderrCopy.CopyToAsync(_stderrLog);
    }

    // ---------------- Linux launch (prlimit when available) ----------------

    private void StartUnix(List<string> arguments, string rid)
    {
        var prlimit = new[] { "/usr/bin/prlimit", "/bin/prlimit" }.FirstOrDefault(File.Exists);
        var psi = new ProcessStartInfo(prlimit ?? _workerExe)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _sandboxDir,
            CreateNoWindow = true,
        };
        foreach (var kv in ScrubbedEnvironment()) psi.Environment[kv.Key] = kv.Value;
        psi.Environment.Remove("LIBHEIF_PLUGIN_PATH");
        if (prlimit != null)
        {
            // NOTE: --as is deliberately not used: the .NET runtime reserves
            // far more virtual address space than its working set. CPU and
            // file-descriptor limits are safe to apply; memory is bounded by
            // the host timeout + crash recovery on this platform.
            psi.ArgumentList.Add($"--cpu={Math.Max(10, _timeoutMs / 1000 + 10)}");
            psi.ArgumentList.Add("--nofile=128");
            psi.ArgumentList.Add("--");
            SandboxLevel = "prlimit";
        }
        else
        {
            SandboxLevel = "process-only";
            SandboxWarning = "prlimit not found; Linux worker runs without kernel resource limits (timeout and crash recovery still apply).";
        }
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        if (prlimit != null) { /* exe path is the next argument after -- */ psi.ArgumentList.Insert(psi.ArgumentList.Count - arguments.Count, _workerExe); }
        _process = Process.Start(psi) ?? throw new InvalidOperationException("Codec worker could not start.");
        _stdin = _process.StandardInput.BaseStream;
        _stdout = _process.StandardOutput.BaseStream;
        var stderrLogPath = Path.Combine(_sandboxDir!, "worker-stderr.log");
        _stderrCopy = _process.StandardError.BaseStream;
        _stderrLog = new FileStream(stderrLogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        _ = _stderrCopy.CopyToAsync(_stderrLog);
    }

    private string ReadStderrTail()
    {
        try
        {
            _stderrLog?.Flush();
            var path = Path.Combine(_sandboxDir ?? "", "worker-stderr.log");
            if (!File.Exists(path)) return "";
            var text = File.ReadAllText(path);
            return text.Length > 500 ? text[^500..] : text;
        }
        catch { return _lastStderr; }
    }

    private void KillWorker()
    {
        try { _job?.Dispose(); } catch { }
        _job = null;
        try
        {
            if (_process != null && !_process.HasExited)
            {
                try { _process.Kill(entireProcessTree: true); } catch { }
                try
                {
                    // Wait until the worker is actually gone (releasing its
                    // loaded plugin files) before returning control.
                    for (int i = 0; i < 50 && !_process.HasExited; i++)
                        if (!_process.WaitForExit(200)) break;
                }
                catch { }
            }
        }
        catch { }
        try { _process?.Dispose(); } catch { }
        _process = null;
        try { _stdin?.Dispose(); } catch { }
        try { _stdout?.Dispose(); } catch { }
        try { _stderrCopy?.Dispose(); } catch { }
        try { _stderrLog?.Dispose(); } catch { }
        _stdin = null; _stdout = null; _stderrCopy = null; _stderrLog = null;
        if (!string.IsNullOrEmpty(_sandboxDir))
        {
            try { Directory.Delete(_sandboxDir, recursive: true); } catch { }
            _sandboxDir = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_process != null && !_process.HasExited && _stdin != null)
            {
                _gate.Wait(2000);
                try
                {
                    var shutdown = Task.Run(async () =>
                    {
                        await CodecIpc.WriteMessageAsync(_stdin, "{\"op\":\"shutdown\"}", ReadOnlyMemory<byte>.Empty);
                    });
                    shutdown.Wait(1000);
                }
                catch { }
                finally { _gate.Release(); }
            }
        }
        catch { }
        KillWorker();
        _gate.Dispose();
    }
}

internal static class JsonObjectLimitsExt
{
    // Named ConcatLimits to keep call sites readable; adds limit fields.
    public static JsonObject ConcatLimits(this JsonObject header, CodecLimits? limits = null)
    {
        var lim = limits ?? CodecLimits.Default;
        header["maxBytes"] = lim.MaxBytes;
        header["maxDimension"] = lim.MaxDimension;
        header["maxPixels"] = lim.MaxPixels;
        return header;
    }
}
