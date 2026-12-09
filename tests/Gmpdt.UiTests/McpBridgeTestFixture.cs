using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using PaintClone;

namespace Gmpdt.UiTests;

internal sealed record McpBridgeLaunch(string FileName, bool UseDotNetHost);

/// <summary>
/// Hosts the production <see cref="MainWindow"/> AutomationServer in a disposable headless window and
/// launches the production GMPDT.Mcp stdio bridge against it. The bridge is always given an explicit
/// --pid, so it never performs its own editor discovery and cannot attach to a user's editor.
/// </summary>
internal sealed class McpBridgeTestFixture : IAsyncDisposable
{
    private static readonly TimeSpan DefaultReadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StartupGrace = TimeSpan.FromMilliseconds(75);

    private readonly MainWindow window;
    private readonly Process bridge;
    private readonly StreamWriter input;
    private readonly StreamReader output;
    private readonly Task stderrDrain;
    private int sequence;

    private McpBridgeTestFixture(MainWindow window, int editorProcessId, Process bridge, StreamWriter input,
        StreamReader output, Task stderrDrain)
    {
        this.window = window;
        this.bridge = bridge;
        this.input = input;
        this.output = output;
        this.stderrDrain = stderrDrain;
        EditorProcessId = editorProcessId;
    }

    /// <summary>The pid the bridge was told to talk to. It is the test process pid unless overridden.</summary>
    public int EditorProcessId { get; }

    /// <summary>The headless editor window, or null when launching a bridge-only probe.</summary>
    public MainWindow Window => window;

    // ------------------------------------------------------------- discovery

    /// <summary>
    /// Finds the built production bridge. Set GMPDT_MCP_BRIDGE to a GMPDT.Mcp.dll path to override,
    /// otherwise the Mcp project's usual Debug/Release output under a repo root is searched.
    /// </summary>
    public static McpBridgeLaunch LocateBridge(out string diagnostic)
    {
        string overridePath = Environment.GetEnvironmentVariable("GMPDT_MCP_BRIDGE");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            if (File.Exists(overridePath))
            {
                diagnostic = null;
                return FromPath(overridePath);
            }

            diagnostic = $"GMPDT_MCP_BRIDGE is set to '{overridePath}', but no file exists there.";
            return null;
        }

        var searched = new List<string>();
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        string configuration = output.Name;
        var artifactsBin = output.Parent?.Parent;
        if (artifactsBin?.Name == "bin")
        {
            string artifact = Path.Combine(artifactsBin.FullName, "PaintClone.Mcp", configuration, "GMPDT.Mcp.dll");
            searched.Add(artifact);
            if (File.Exists(artifact))
            {
                diagnostic = null;
                return FromPath(artifact);
            }
        }
        foreach (string root in CandidateRoots())
        {
            foreach (string buildConfig in new[] { "Release", "Debug" }.OrderByDescending(
                config => string.Equals(output.Parent?.Name, config, StringComparison.OrdinalIgnoreCase)))
            {
                string directory = Path.Combine(root, "Mcp", "bin", buildConfig, "net10.0");
                foreach (string name in BridgeFileNames())
                {
                    string path = Path.Combine(directory, name);
                    searched.Add(path);
                    if (File.Exists(path))
                    {
                        diagnostic = null;
                        return FromPath(path);
                    }
                }
            }
        }

        foreach (string name in BridgeFileNames())
        {
            string path = Path.Combine(AppContext.BaseDirectory, name);
            searched.Add(path);
            if (File.Exists(path))
            {
                diagnostic = null;
                return FromPath(path);
            }
        }

        diagnostic =
            "The production GMPDT.Mcp bridge could not be found. Build it before running these contract tests, e.g. " +
            "'dotnet build Mcp/PaintClone.Mcp.csproj -c Debug'. Alternatively add a build-only project reference to " +
            "tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj " +
            "(<ProjectReference Include=\"../../Mcp/PaintClone.Mcp.csproj\" ReferenceOutputAssembly=\"false\" />) or set " +
            "GMPDT_MCP_BRIDGE to the full path of GMPDT.Mcp.dll. Searched: " +
            string.Join("; ", searched.Distinct(StringComparer.Ordinal));
        return null;
    }

    private static IEnumerable<string> CandidateRoots()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            DirectoryInfo directory;
            try { directory = new DirectoryInfo(start); }
            catch { continue; }
            for (int depth = 0; depth < 12 && directory != null; depth++, directory = directory.Parent)
                if (seen.Add(directory.FullName)) yield return directory.FullName;
        }
    }

    private static IEnumerable<string> BridgeFileNames()
    {
        yield return "GMPDT.Mcp.dll";
        yield return OperatingSystem.IsWindows() ? "GMPDT.Mcp.exe" : "GMPDT.Mcp";
        yield return "GMPDT.Mcp.exe";
    }

    private static McpBridgeLaunch FromPath(string path) =>
        new(path, string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------- lifecycle

    /// <summary>
    /// Starts the bridge subprocess. When <paramref name="createEditorWindow"/> is true a headless
    /// editor window (and therefore its AutomationServer) is created in this process; otherwise the
    /// bridge is launched as a probe that should fail to reach the requested pid.
    /// </summary>
    public static async Task<McpBridgeTestFixture> StartAsync(McpBridgeLaunch launch, int? editorProcessId = null,
        bool createEditorWindow = true)
    {
        MainWindow window = null;
        Process process = null;
        try
        {
            if (createEditorWindow)
            {
                window = new MainWindow();
                window.SetLocalMcpEnabled(true);
                window.Show();
                Dispatcher.UIThread.RunJobs();
            }

            int pid = editorProcessId ?? Environment.ProcessId;
            var info = new ProcessStartInfo
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            if (launch.UseDotNetHost)
            {
                info.FileName = DotnetHost();
                info.ArgumentList.Add(launch.FileName);
            }
            else
            {
                info.FileName = launch.FileName;
            }
            info.ArgumentList.Add("--pid");
            info.ArgumentList.Add(pid.ToString(CultureInfo.InvariantCulture));

            process = Process.Start(info)
                ?? throw new InvalidOperationException("Failed to start the GMPDT.Mcp bridge process.");
            process.StandardInput.AutoFlush = true;
            var stderr = Task.Run(async () =>
            {
                try { await process.StandardError.ReadToEndAsync(); }
                catch { }
            });

            // Let a bridge that rejects its arguments fail fast instead of producing an opaque read timeout.
            await Task.Delay(StartupGrace);
            if (process.HasExited)
                throw new InvalidOperationException(
                    $"The GMPDT.Mcp bridge exited during startup with code {process.ExitCode}.");

            return new McpBridgeTestFixture(window, pid, process, process.StandardInput, process.StandardOutput, stderr);
        }
        catch
        {
            try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); } catch { }
            process?.Dispose();
            if (window != null)
            {
                try { window.Close(); } catch { }
            }
            throw;
        }
    }

    private static string DotnetHost()
    {
        string host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return string.IsNullOrWhiteSpace(host) ? "dotnet" : host;
    }

    // ------------------------------------------------------------- JSON-RPC

    public async Task<JsonElement> RequestAsync(string method, object parameters = null, TimeSpan? timeout = null)
    {
        int id = Interlocked.Increment(ref sequence);
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
        };
        if (parameters is not null) message["params"] = JsonSerializer.SerializeToNode(parameters);

        await WriteLineAsync(message.ToJsonString());
        return await ReadResponseAsync(id, timeout ?? DefaultReadTimeout);
    }

    public Task SendNotificationAsync(string method) =>
        WriteLineAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method }.ToJsonString());

    public Task WriteRawAsync(string raw) => WriteLineAsync(raw);

    /// <summary>Reads and parses the next stdout line regardless of its id (used for raw/notification checks).</summary>
    public async Task<JsonElement> ReadMessageAsync(TimeSpan? timeout = null)
    {
        string line = await ReadLineAsync(timeout ?? DefaultReadTimeout);
        using var document = JsonDocument.Parse(line);
        return document.RootElement.Clone();
    }

    private async Task<JsonElement> ReadResponseAsync(int id, TimeSpan timeout)
    {
        while (true)
        {
            JsonElement root = await ReadMessageAsync(timeout);
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("id", out JsonElement idElement) &&
                idElement.ValueKind == JsonValueKind.Number &&
                idElement.TryGetInt32(out int actual) && actual == id)
                return root;
        }
    }

    private async Task WriteLineAsync(string line)
    {
        await input.WriteLineAsync(line);
        await input.FlushAsync();
    }

    private async Task<string> ReadLineAsync(TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        try
        {
            string line = await output.ReadLineAsync(cancellation.Token);
            if (line == null)
                throw new InvalidOperationException("GMPDT.Mcp closed its stdout before replying.");
            return line;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw new TimeoutException($"GMPDT.Mcp did not answer within {timeout.TotalSeconds:0} seconds.");
        }
    }

    // ------------------------------------------------------------- cleanup

    public async ValueTask DisposeAsync()
    {
        CloseEditor();
        await StopBridgeAsync();
        // The AutomationServer loop observes cancellation asynchronously; give it a moment to release
        // the process-pid endpoint before a later test binds its own server to the same name.
        await Task.Delay(150);
    }

    private void CloseEditor()
    {
        if (window == null) return;
        if (Dispatcher.UIThread.CheckAccess()) CloseEditorOnUiThread();
        else Dispatcher.UIThread.Invoke(CloseEditorOnUiThread);
    }

    private void CloseEditorOnUiThread()
    {
        try
        {
            for (int guard = 0; guard < 64; guard++)
            {
                JsonElement state = JsonSerializer.SerializeToElement(window.ExecuteAutomation(
                    "get_state", JsonSerializer.SerializeToElement(new { })));
                if (!state.TryGetProperty("tabs", out JsonElement tabs) ||
                    tabs.ValueKind != JsonValueKind.Array || tabs.GetArrayLength() == 0)
                    break;
                window.ExecuteAutomation("close_tab", JsonSerializer.SerializeToElement(
                    new { index = tabs.GetArrayLength() - 1, discard = true }));
            }
        }
        catch { }

        Dispatcher.UIThread.RunJobs();
        try
        {
            foreach (var owned in window.OwnedWindows.ToArray()) owned.Close();
            Dispatcher.UIThread.RunJobs();
            window.Close();
        }
        catch { }
        Dispatcher.UIThread.RunJobs();
    }

    private async Task StopBridgeAsync()
    {
        try { input?.Close(); } catch { }
        try
        {
            if (bridge is { HasExited: false } && !bridge.WaitForExit(500))
            {
                try { bridge.Kill(entireProcessTree: true); } catch { }
            }
            if (bridge != null)
                await bridge.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch { }
        finally
        {
            try { if (stderrDrain != null) stderrDrain.Wait(TimeSpan.FromSeconds(1)); } catch { }
            try { output?.Dispose(); } catch { }
            try { input?.Dispose(); } catch { }
            try { bridge?.Dispose(); } catch { }
        }
    }
}
