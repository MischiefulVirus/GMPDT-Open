// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace PaintClone.Mcp;

static class Program
{
    private const string CurrentProtocol = "2025-11-25";
    private static readonly string[] Protocols = { CurrentProtocol, "2025-06-18", "2025-03-26", "2024-11-05" };
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });
    private static readonly JsonElement Tools = LoadTools();
    private static readonly Dictionary<string, JsonElement> Schemas = Tools.EnumerateArray()
        .ToDictionary(tool => tool.GetProperty("name").GetString()!, tool => tool.GetProperty("inputSchema"),
            StringComparer.Ordinal);
    private static int? processId;

    private static async Task<int> Main(string[] args)
    {
        Console.InputEncoding = Utf8;
        Console.OutputEncoding = Utf8;
        var positional = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] != "--pid") { positional.Add(args[i]); continue; }
            if (++i >= args.Length || !int.TryParse(args[i], out int id) || id <= 0)
            {
                Console.Error.WriteLine("--pid needs a GMPDT process ID.");
                return 2;
            }
            processId = id;
        }

        try
        {
            if (positional.Count == 0) await Serve();
            else if (positional is ["list"]) Console.WriteLine(Tools.GetRawText());
            else if (positional is ["call", var name] || (positional.Count == 3 && positional[0] == "call"))
            {
                var tool = positional[1];
                string json = positional.Count == 3 ? positional[2] : "{}";
                if (json == "-") json = await Console.In.ReadToEndAsync();
                using var input = JsonDocument.Parse(json);
                var result = await CallEditor(tool, input.RootElement);
                Console.WriteLine(result.GetRawText());
                if (!result.GetProperty("ok").GetBoolean()) return 1;
            }
            else
            {
                Console.Error.WriteLine("Usage: GMPDT.Mcp [--pid N] [list | call TOOL [JSON|-]]");
                return 2;
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static JsonElement LoadTools()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PaintClone.Mcp.tools.json")
            ?? throw new InvalidOperationException("Missing MCP tool definitions.");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.Clone();
    }

    private static async Task Serve()
    {
        var frames = new BoundedLineReader(Console.In, 2_000_000);
        while (await frames.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            object? response;
            try
            {
                using var message = JsonDocument.Parse(line);
                response = await Handle(message.RootElement);
            }
            catch (JsonException) { response = Error(null, -32700, "Invalid JSON"); }
            if (response != null) await Console.Out.WriteLineAsync(JsonSerializer.Serialize(response));
        }
    }

    private static async Task<object?> Handle(JsonElement request)
    {
        if (request.ValueKind != JsonValueKind.Object ||
            !request.TryGetProperty("jsonrpc", out var protocol) || protocol.ValueKind != JsonValueKind.String ||
            protocol.GetString() != "2.0" ||
            !request.TryGetProperty("method", out var methodValue) || methodValue.ValueKind != JsonValueKind.String)
            return Error(null, -32600, "Invalid JSON-RPC request");

        if (!request.TryGetProperty("id", out var id)) return null; // JSON-RPC notification.
        if (id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
            return Error(null, -32600, "Invalid request ID");

        string? method = methodValue.GetString();
        var p = request.TryGetProperty("params", out var arguments) ? arguments : Empty;
        if (p.ValueKind != JsonValueKind.Object) return Error(id, -32602, "params must be an object");
        if (method == "initialize")
        {
            string? requested = p.TryGetProperty("protocolVersion", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() : null;
            return Reply(id, new
            {
                protocolVersion = Protocols.Contains(requested) ? requested : CurrentProtocol,
                serverInfo = new { name = "gmpdt", version = "1.0.0" },
                capabilities = new { tools = new { } },
                instructions = "Start GMPDT and enable local MCP control under the Automation menu."
            });
        }

        if (method == "ping") return Reply(id, Empty);
        if (method == "tools/list") return Reply(id, new { tools = Tools });
        if (method != "tools/call") return Error(id, -32601, "Unknown method");
        if (!p.TryGetProperty("name", out var tool) || tool.ValueKind != JsonValueKind.String ||
            !Schemas.TryGetValue(tool.GetString()!, out var schema))
            return Error(id, -32602, "Unknown tool");
        var input = p.TryGetProperty("arguments", out var a) ? a : Empty;
        if (!ToolArguments.Matches(schema, input)) return Error(id, -32602, "arguments do not match the tool schema");

        string name = tool.GetString()!;
        try
        {
            var result = await CallEditor(name, input);
            if (!result.GetProperty("ok").GetBoolean())
                return ToolResult(id, result.GetProperty("error").GetString()!, true);

            var value = result.GetProperty("value");
            if (name == "get_preview")
                return Reply(id, new
                {
                    content = new[]
                    {
                        new { type = "image", data = value.GetProperty("data").GetString(),
                            mimeType = value.GetProperty("mimeType").GetString() }
                    }
                });

            return ToolResult(id, value.GetRawText(), false);
        }
        catch (Exception ex)
        {
            return ToolResult(id, ex.Message, true);
        }
    }

    private static object Reply(JsonElement id, object result) => new { jsonrpc = "2.0", id = id.Clone(), result };
    private static object Error(JsonElement? id, int code, string message) =>
        new { jsonrpc = "2.0", id = id?.Clone(), error = new { code, message } };
    private static object ToolResult(JsonElement id, string message, bool failed) =>
        Reply(id, new { content = new[] { new { type = "text", text = message } }, isError = failed });

    private static async Task<JsonElement> CallEditor(string name, JsonElement args)
    {
        if (!Schemas.TryGetValue(name, out var schema)) throw new ArgumentException("Unknown tool: " + name);
        if (!ToolArguments.Matches(schema, args)) throw new ArgumentException("Arguments do not match the tool schema.");
        int pid = processId ?? FindEditor();
        using var pipe = new NamedPipeClientStream(".", "paintclone.editor." + pid, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(1500);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("The editor did not respond. Start GMPDT and retry.");
        }

        using var reader = new StreamReader(pipe, Utf8, false, 4096, true);
        using var writer = new StreamWriter(pipe, Utf8, 4096, true) { AutoFlush = true };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await writer.WriteLineAsync(JsonSerializer.Serialize(new { name, arguments = args }).AsMemory(), timeout.Token);
        string line = await new BoundedLineReader(reader, 32_000_000).ReadLineAsync(timeout.Token)
            ?? throw new IOException("The editor closed before answering.");
        using var response = JsonDocument.Parse(line);
        return response.RootElement.Clone();
    }

    private static int FindEditor()
    {
        string[] names = OperatingSystem.IsWindows()
            ? new[] { "GMPDT", "PaintClone" }
            : new[] { "GMPDT.Linux", "GMPDT" };
        var processes = names.SelectMany(Process.GetProcessesByName).ToArray();
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                if (processes.Length == 1) return processes[0].Id;
                if (processes.Length > 1) throw new InvalidOperationException("Multiple GMPDT windows are running. Pass --pid.");
                throw new InvalidOperationException("Start GMPDT.Linux first, or pass --pid.");
            }
            string exe = Path.Combine(AppContext.BaseDirectory, "GMPDT.exe");
            string legacy = Path.Combine(AppContext.BaseDirectory, "PaintClone.exe");
            int[] matching = processes.Where(p =>
            {
                try { return string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.MainModule?.FileName, legacy, StringComparison.OrdinalIgnoreCase); }
                catch (System.ComponentModel.Win32Exception) { return false; }
                catch (InvalidOperationException) { return false; }
            }).Select(p => p.Id).ToArray();
            if (matching.Length == 1) return matching[0];
            if (matching.Length > 1) throw new InvalidOperationException("Multiple GMPDT windows are running. Pass --pid.");
            throw new InvalidOperationException("Start GMPDT.exe from the same folder as GMPDT.Mcp.exe.");
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }
}
