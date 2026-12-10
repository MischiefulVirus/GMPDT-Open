// SPDX-License-Identifier: GPL-3.0-or-later
// GMPDT codec worker: runs ONE plugin package's codecs out-of-process and
// serves them over the versioned pipe protocol in docs/CODEC-IPC.md.
// The host (GMPDT) never loads plugin assemblies itself; this process does,
// inside whatever OS restrictions the host launcher applied (job object /
// low-integrity token on Windows, prlimit on Linux — see CodecPlugins.cs).
// stdout is reserved for protocol framing; all console output is discarded.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Gmpdt.Codecs;

namespace Gmpdt.CodecWorker;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        string pluginDir = Arg(args, "--plugin-dir") ?? "";
        string sandboxDir = Arg(args, "--sandbox-dir") ?? Path.GetTempPath();
        ScrubEnvironment(sandboxDir);
        string rid = Arg(args, "--rid") ?? (OperatingSystem.IsWindows() ? "win-x64" : "linux-x64");
        if (pluginDir.Length == 0) return 2;
        Directory.CreateDirectory(sandboxDir);

        ICodecPlugin plugin;
        try
        {
            plugin = LoadPlugin(pluginDir, rid, sandboxDir, args);
        }
        catch (Exception ex)
        {
            // Report load failure on stderr file (host reads --stderr-log) and exit.
            TryWriteStderrLog(args, ex);
            return 3;
        }

        var stdin = Console.OpenStandardInput();
        var stdout = Console.OpenStandardOutput();
        try
        {
            while (true)
            {
                (string headerJson, byte[] payload) msg;
                try { msg = await CodecIpc.ReadMessageAsync(stdin); }
                catch (EndOfStreamException) { return 0; }
                var header = JsonNode.Parse(msg.headerJson) as JsonObject ?? new JsonObject();
                string op = header["op"]?.GetValue<string>() ?? "";
                try
                {
                    switch (op)
                    {
                        case "ping":
                            await Respond(stdout, new JsonObject { ["op"] = "pong", ["protocol"] = CodecIpc.ProtocolVersion });
                            break;
                        case "shutdown":
                            return 0;
                        case "list":
                            await Respond(stdout, ListResponse(plugin));
                            break;
                        case "validate":
                        {
                            var codec = Find(plugin, header);
                            int w = header["width"]?.GetValue<int>() ?? 0;
                            int h = header["height"]?.GetValue<int>() ?? 0;
                            codec.ValidateSize(w, h, Limits(header));
                            await Respond(stdout, new JsonObject { ["op"] = "ok" });
                            break;
                        }
                        case "decode":
                        {
                            var codec = Find(plugin, header);
                            var image = codec.Decode(msg.payload, Limits(header));
                            await Respond(stdout, new JsonObject
                            {
                                ["op"] = "image", ["width"] = image.Width, ["height"] = image.Height,
                            }, image.Rgba);
                            break;
                        }
                        case "encode":
                        {
                            var codec = Find(plugin, header);
                            int w = header["width"]?.GetValue<int>() ?? throw new InvalidDataException("Missing width.");
                            int h = header["height"]?.GetValue<int>() ?? throw new InvalidDataException("Missing height.");
                            var image = new CodecImage(w, h, msg.payload, Limits(header));
                            var bytes = codec.Encode(image, Limits(header));
                            await Respond(stdout, new JsonObject { ["op"] = "bytes" }, bytes);
                            break;
                        }
                        default:
                            await Respond(stdout, Error("UnknownOp", $"Unknown operation '{op}'."));
                            break;
                    }
                }
                catch (Exception ex)
                {
                    await Respond(stdout, Error(ex.GetType().Name, ex.Message));
                }
            }
        }
        catch (Exception)
        {
            return 1;
        }
    }

    // The worker inherits the host environment at launch (the low-integrity
    // CreateProcessAsUser path cannot take a custom block reliably); scrub
    // it here, before any plugin code is loaded, down to an allowlist.
    private static void ScrubEnvironment(string sandboxDir)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "SystemRoot", "WINDIR", "DOTNET_ROOT" };
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            var key = (string)entry.Key;
            if (!keep.Contains(key)) Environment.SetEnvironmentVariable(key, null);
        }
        Environment.SetEnvironmentVariable("TEMP", sandboxDir);
        Environment.SetEnvironmentVariable("TMP", sandboxDir);
        Environment.SetEnvironmentVariable("PATH",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32"));
        Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("LIBHEIF_PLUGIN_PATH", null);
    }

    private static async Task Respond(Stream stdout, JsonObject header, byte[] payload = null)
    {
        await CodecIpc.WriteMessageAsync(stdout, header.ToJsonString(), payload ?? Array.Empty<byte>());
    }

    private static JsonObject Error(string type, string message) =>
        new() { ["op"] = "error", ["errorType"] = type, ["message"] = message.Length > 500 ? message[..500] : message };

    private static JsonObject ListResponse(ICodecPlugin plugin)
    {
        var codecs = new JsonArray();
        foreach (var c in plugin.Codecs)
        {
            codecs.Add(new JsonObject
            {
                ["id"] = c.Id,
                ["displayName"] = c.DisplayName,
                ["extensions"] = new JsonArray(c.Extensions.Select(e => (JsonNode)JsonValue.Create(e)!).ToArray<JsonNode>()),
                ["exportExtensions"] = new JsonArray(c.ExportExtensions.Select(e => (JsonNode)JsonValue.Create(e)!).ToArray<JsonNode>()),
                ["canDecode"] = c.CanDecode,
                ["canEncode"] = c.CanEncode,
                ["alpha"] = c.Alpha == AlphaHandling.CompositeOnWhite ? "compositeOnWhite" : "preserve",
                ["conversionNote"] = c.ConversionNote ?? "",
            });
        }
        return new JsonObject
        {
            ["op"] = "codecs",
            ["pluginApi"] = CodecSdk.ApiVersion,
            ["protocol"] = CodecIpc.ProtocolVersion,
            ["codecs"] = codecs,
        };
    }

    private static IImageCodec Find(ICodecPlugin plugin, JsonObject header)
    {
        string id = header["codec"]?.GetValue<string>() ?? throw new InvalidDataException("Missing codec id.");
        return plugin.Codecs.FirstOrDefault(c => c.Id == id)
            ?? throw new NotSupportedException($"Codec '{id}' is not provided by this package.");
    }

    private static CodecLimits Limits(JsonObject header) => new()
    {
        MaxBytes = header["maxBytes"]?.GetValue<int>() ?? CodecLimits.Default.MaxBytes,
        MaxDimension = header["maxDimension"]?.GetValue<int>() ?? CodecLimits.Default.MaxDimension,
        MaxPixels = header["maxPixels"]?.GetValue<int>() ?? CodecLimits.Default.MaxPixels,
    };

    private static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static void TryWriteStderrLog(string[] args, Exception ex)
    {
        var log = Arg(args, "--stderr-log");
        if (log == null) return;
        try { File.WriteAllText(log, ex.ToString()); } catch { }
    }

    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly string _pluginDir;
        private readonly string _rid;

        public PluginLoadContext(string pluginDir, string rid) : base("codec-worker-plugin", isCollectible: false)
        {
            _pluginDir = pluginDir;
            _rid = rid;
        }

        protected override Assembly Load(AssemblyName assemblyName)
        {
            if (string.Equals(assemblyName.Name, typeof(IImageCodec).Assembly.GetName().Name, StringComparison.Ordinal))
                return null; // shared SDK from the default context
            var path = Path.Combine(_pluginDir, assemblyName.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(Path.GetFullPath(path)) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var nativeDir = Path.Combine(_pluginDir, "runtimes", _rid, "native");
            foreach (var candidate in Candidates(unmanagedDllName))
            {
                var path = Path.Combine(nativeDir, candidate);
                if (File.Exists(path)) return LoadUnmanagedDllFromPath(Path.GetFullPath(path));
                var root = Path.Combine(_pluginDir, candidate);
                if (File.Exists(root)) return LoadUnmanagedDllFromPath(Path.GetFullPath(root));
            }
            return IntPtr.Zero;
        }

        private static IEnumerable<string> Candidates(string name)
        {
            yield return name;
            if (!name.StartsWith("lib", StringComparison.Ordinal)) yield return "lib" + name;
            foreach (var ext in new[] { ".dll", ".so", ".dylib" })
                if (!name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    yield return name + ext;
                    yield return "lib" + name + ext;
                }
        }
    }

    private static ICodecPlugin LoadPlugin(string pluginDir, string rid, string sandboxDir, string[] args)
    {
        string entry = Arg(args, "--entry") ?? throw new InvalidOperationException("Missing --entry assembly.");
        if (entry.Contains('/') || entry.Contains('\\') || !entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid entry assembly name.");
        var context = new PluginLoadContext(pluginDir, rid);
        var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(pluginDir, entry)));
        var pluginType = assembly.GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(ICodecPlugin).IsAssignableFrom(t)
                && t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal).FirstOrDefault()
            ?? throw new InvalidOperationException("Plugin assembly exposes no ICodecPlugin implementation.");
        var plugin = (ICodecPlugin)Activator.CreateInstance(pluginType)!;
        plugin.Initialize(new PluginContext(pluginDir, rid, sandboxDir));
        return plugin;
    }
}
