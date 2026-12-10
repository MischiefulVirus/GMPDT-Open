using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Xunit;

namespace Gmpdt.UiTests;

/// <summary>
/// End-to-end contract tests for the production GMPDT.Mcp stdio bridge talking to the production
/// MainWindow AutomationServer. Every test hosts its own disposable headless editor on this
/// process's pid and passes that pid explicitly to the bridge; nothing is discovered and no user
/// editor is contacted.
/// </summary>
public class McpBridgeParityTests
{
    private const string CurrentProtocol = "2025-11-25";

    private static McpBridgeLaunch RequireBridge()
    {
        McpBridgeLaunch launch = McpBridgeTestFixture.LocateBridge(out string diagnostic);
        Assert.True(launch != null, diagnostic);
        return launch;
    }

    private static Task<JsonElement> InitializeAsync(McpBridgeTestFixture bridge, string protocolVersion) =>
        bridge.RequestAsync("initialize", new
        {
            protocolVersion,
            capabilities = new { },
            clientInfo = new { name = "gmpdt-parity-tests", version = "1.0" },
        });

    private static async Task<JsonElement> CallToolResultAsync(McpBridgeTestFixture bridge, string name, object arguments)
    {
        JsonElement response = await bridge.RequestAsync("tools/call", new { name, arguments = arguments ?? new { } });
        Assert.True(response.TryGetProperty("result", out JsonElement result),
            $"tools/call {name} returned a transport error: {response.GetRawText()}");
        bool isError = result.TryGetProperty("isError", out JsonElement flag) && flag.GetBoolean();
        Assert.False(isError, $"tools/call {name} failed: {result.GetRawText()}");
        return result;
    }

    private static JsonElement FirstItem(JsonElement array) => array.EnumerateArray().First();

    private static JsonElement ToolValue(JsonElement result)
    {
        JsonElement content = FirstItem(result.GetProperty("content"));
        string text = content.GetProperty("text").GetString();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task<JsonElement> ToolValueAsync(McpBridgeTestFixture bridge, string name, object arguments) =>
        ToolValue(await CallToolResultAsync(bridge, name, arguments));

    /// <summary>Retries get_state until the automation listener is accepting same-user connections.</summary>
    private static async Task<JsonElement> WaitForEditorAsync(McpBridgeTestFixture bridge)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        string last = "<none>";
        while (DateTime.UtcNow < deadline)
        {
            JsonElement response = await bridge.RequestAsync("tools/call", new { name = "get_state", arguments = new { } });
            if (response.TryGetProperty("result", out JsonElement result) &&
                (!result.TryGetProperty("isError", out JsonElement flag) || !flag.GetBoolean()))
                return result;
            last = response.GetRawText();
            await Task.Delay(100);
        }
        throw new TimeoutException($"The headless editor automation pipe never accepted a call. Last response: {last}");
    }

    [AvaloniaFact]
    public async Task Initialize_Handshake_Enforces_The_Production_Json_Rpc_Contract()
    {
        McpBridgeLaunch launch = RequireBridge();
        await using var bridge = await McpBridgeTestFixture.StartAsync(launch);

        // Malformed input is reported as a JSON parse error with a null id.
        await bridge.WriteRawAsync("{");
        JsonElement parseError = await bridge.ReadMessageAsync();
        Assert.Equal(-32700, parseError.GetProperty("error").GetProperty("code").GetInt32());

        // A supported version is echoed back and the server advertises the tools capability.
        JsonElement initialized = await InitializeAsync(bridge, "2025-03-26");
        JsonElement initResult = initialized.GetProperty("result");
        Assert.Equal("2025-03-26", initResult.GetProperty("protocolVersion").GetString());
        Assert.Equal("gmpdt", initResult.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.True(initResult.GetProperty("capabilities").TryGetProperty("tools", out _),
            "initialize must advertise the tools capability");
        Assert.False(string.IsNullOrWhiteSpace(initResult.GetProperty("instructions").GetString()));

        // The initialized notification must not produce a reply: the next stdout line is our raw ping.
        await bridge.SendNotificationAsync("notifications/initialized");
        await bridge.WriteRawAsync("{\"jsonrpc\":\"2.0\",\"id\":4242,\"method\":\"ping\",\"params\":{}}");
        JsonElement ping = await bridge.ReadMessageAsync();
        Assert.Equal(4242, ping.GetProperty("id").GetInt32());
        Assert.Equal(JsonValueKind.Object, ping.GetProperty("result").ValueKind);

        // An unknown protocol version falls back to the current production protocol.
        JsonElement fallback = await InitializeAsync(bridge, "1999-01-01");
        Assert.Equal(CurrentProtocol, fallback.GetProperty("result").GetProperty("protocolVersion").GetString());

        // Unknown methods produce the standard JSON-RPC method-not-found error.
        JsonElement unknown = await bridge.RequestAsync("unsupported/method");
        Assert.Equal(-32601, unknown.GetProperty("error").GetProperty("code").GetInt32());
    }

    [AvaloniaFact]
    public async Task Tools_List_Returns_The_Production_Manifest_With_Object_Schemas()
    {
        McpBridgeLaunch launch = RequireBridge();
        await using var bridge = await McpBridgeTestFixture.StartAsync(launch);

        await InitializeAsync(bridge, CurrentProtocol);
        JsonElement listed = await bridge.RequestAsync("tools/list", new { });
        JsonElement tools = listed.GetProperty("result").GetProperty("tools");
        string[] names = tools.EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToArray();

        Assert.Equal(53, names.Length);
        Assert.Equal(names.Length, names.Distinct(StringComparer.Ordinal).Count());

        string[] core =
        {
            "get_state", "get_preview", "new_image", "open_image", "add_layer", "set_layer",
            "select_layer", "paint_stroke", "sample_pixel", "history", "save_as",
        };
        foreach (string name in core) Assert.Contains(name, names);

        JsonElement newImage = tools.EnumerateArray().Single(tool => tool.GetProperty("name").GetString() == "new_image");
        string[] required = newImage.GetProperty("inputSchema").GetProperty("required")
            .EnumerateArray().Select(value => value.GetString()).ToArray();
        Assert.Contains("width", required);
        Assert.Contains("height", required);

        JsonElement points = tools.EnumerateArray().Single(tool => tool.GetProperty("name").GetString() == "paint_stroke")
            .GetProperty("inputSchema").GetProperty("properties").GetProperty("points");
        Assert.Equal("array", points.GetProperty("type").GetString());

        Assert.All(tools.EnumerateArray(),
            tool => Assert.Equal("object", tool.GetProperty("inputSchema").GetProperty("type").GetString()));

        // Schema validation happens before the call reaches the editor.
        JsonElement rejected = await bridge.RequestAsync("tools/call", new { name = "new_image", arguments = new { width = 0, height = 32 } });
        Assert.Equal(-32602, rejected.GetProperty("error").GetProperty("code").GetInt32());
    }

    [AvaloniaFact]
    public async Task Bridge_Reaches_This_Headless_Editor_On_The_Same_User_Pipe_And_Honors_The_Explicit_Pid()
    {
        McpBridgeLaunch launch = RequireBridge();
        await using var editor = await McpBridgeTestFixture.StartAsync(launch);
        await InitializeAsync(editor, CurrentProtocol);

        JsonElement state = ToolValue(await WaitForEditorAsync(editor));
        Assert.Equal(Environment.ProcessId, editor.EditorProcessId);
        Assert.Equal("Brush", state.GetProperty("activeTool").GetString());
        Assert.True(state.GetProperty("tabs").GetArrayLength() >= 1,
            "the headless editor should already own its start-up tab");

        // An editor is reachable on this process pid, yet a bridge started with a different explicit
        // pid must fail rather than discover anything. int.MaxValue is never a live process pid.
        await using var wrongPid = await McpBridgeTestFixture.StartAsync(launch,
            editorProcessId: int.MaxValue, createEditorWindow: false);
        await InitializeAsync(wrongPid, CurrentProtocol);
        JsonElement reply = await wrongPid.RequestAsync("tools/call", new { name = "get_state", arguments = new { } });
        Assert.True(reply.TryGetProperty("result", out JsonElement wrongResult),
            $"an unreachable pid should still return a JSON-RPC result: {reply.GetRawText()}");
        Assert.True(wrongResult.GetProperty("isError").GetBoolean(),
            "calls against an unreachable pid must fail instead of discovering another editor");
        Assert.False(string.IsNullOrWhiteSpace(FirstItem(wrongResult.GetProperty("content")).GetProperty("text").GetString()));
    }

    [AvaloniaFact]
    public async Task Scratch_Document_Layer_Paint_Undo_Redo_And_Preview_Work_Through_Tools()
    {
        McpBridgeLaunch launch = RequireBridge();
        await using var bridge = await McpBridgeTestFixture.StartAsync(launch);
        await InitializeAsync(bridge, CurrentProtocol);
        await WaitForEditorAsync(bridge);

        JsonElement created = await ToolValueAsync(bridge, "new_image",
            new { width = 64, height = 48, transparent = true, name = "MCP parity scratch" });
        Assert.Equal("MCP parity scratch", created.GetProperty("name").GetString());
        Assert.Equal(64, created.GetProperty("width").GetInt32());
        Assert.Equal(48, created.GetProperty("height").GetInt32());

        JsonElement added = await ToolValueAsync(bridge, "add_layer", new { name = "Ink" });
        Assert.Equal(1, added.GetProperty("index").GetInt32());

        await CallToolResultAsync(bridge, "set_layer", new { name = "Ink", opacity = 0.5 });
        JsonElement layers = ToolValue(await CallToolResultAsync(bridge, "get_state", new { })).GetProperty("layers");
        Assert.Equal(2, layers.GetArrayLength());
        JsonElement ink = layers.EnumerateArray().Single(layer => layer.GetProperty("index").GetInt32() == 1);
        Assert.Equal("Ink", ink.GetProperty("name").GetString());
        Assert.Equal(0.5f, ink.GetProperty("opacity").GetSingle(), 3);
        Assert.True(ink.GetProperty("active").GetBoolean());

        await CallToolResultAsync(bridge, "select_layer", new { index = 0 });
        await CallToolResultAsync(bridge, "paint_stroke", new
        {
            size = 10,
            antialias = false,
            color = "#000000",
            points = new[] { new { x = 10, y = 12 }, new { x = 20, y = 12 } },
        });

        JsonElement painted = await ToolValueAsync(bridge, "sample_pixel", new { x = 15, y = 12 });
        Assert.Equal("#FF000000", painted.GetProperty("color").GetString());

        await CallToolResultAsync(bridge, "history", new { action = "undo" });
        JsonElement undone = await ToolValueAsync(bridge, "sample_pixel", new { x = 15, y = 12 });
        Assert.Equal("#00000000", undone.GetProperty("color").GetString());

        await CallToolResultAsync(bridge, "history", new { action = "redo" });
        JsonElement redone = await ToolValueAsync(bridge, "sample_pixel", new { x = 15, y = 12 });
        Assert.Equal("#FF000000", redone.GetProperty("color").GetString());

        JsonElement preview = await CallToolResultAsync(bridge, "get_preview", new { maxSize = 64 });
        JsonElement image = FirstItem(preview.GetProperty("content"));
        Assert.Equal("image", image.GetProperty("type").GetString());
        Assert.Equal("image/png", image.GetProperty("mimeType").GetString());
        byte[] png = Convert.FromBase64String(image.GetProperty("data").GetString());
        Assert.True(png.Length > 8, "the preview payload should be a non-trivial PNG");
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());
    }

    [AvaloniaFact]
    public async Task Editor_Requires_Explicit_Opt_In_And_Disabling_Stops_Tool_Calls()
    {
        await using var bridge = await McpBridgeTestFixture.StartAsync(RequireBridge(), createEditorWindow: false);
        var window = new PaintClone.MainWindow();
        window.Show();
        try
        {
            await InitializeAsync(bridge, CurrentProtocol);
            var disabled = await bridge.RequestAsync("tools/call", new { name = "get_state", arguments = new { } });
            Assert.True(disabled.GetProperty("result").GetProperty("isError").GetBoolean());
            window.SetLocalMcpEnabled(true);
            await WaitForEditorAsync(bridge);
            window.SetLocalMcpEnabled(false);
            var disabledAgain = await bridge.RequestAsync("tools/call", new { name = "get_state", arguments = new { } });
            Assert.True(disabledAgain.GetProperty("result").GetProperty("isError").GetBoolean());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Selection_And_Text_Drafts_Use_Real_Bridge_And_Preserve_Commit_Boundaries()
    {
        await using var bridge = await McpBridgeTestFixture.StartAsync(RequireBridge());
        await InitializeAsync(bridge, CurrentProtocol);
        await WaitForEditorAsync(bridge);
        await ToolValueAsync(bridge, "new_image", new { width = 64, height = 48, transparent = true });
        await ToolValueAsync(bridge, "paint_stroke", new
        {
            size = 4, antialias = false, color = "#FF0000", points = new[] { new { x = 5, y = 5 } },
        });
        var source = await ToolValueAsync(bridge, "sample_pixel", new { x = 5, y = 5 });
        Assert.Equal("#FFFF0000", source.GetProperty("color").GetString());
        await ToolValueAsync(bridge, "select_rectangle", new { x = 2, y = 2, width = 8, height = 8 });
        await ToolValueAsync(bridge, "transform_selection",
            new { x = 20, y = 20, width = 8, height = 8, mode = "copy_pixels" });
        var pending = (await ToolValueAsync(bridge, "get_state", new { })).GetProperty("pendingEdit");
        Assert.Equal(20, pending.GetProperty("x").GetInt32());
        var before = await ToolValueAsync(bridge, "sample_pixel", new { x = 23, y = 23 });
        Assert.Equal("#00000000", before.GetProperty("color").GetString());
        await ToolValueAsync(bridge, "set_placement", new { x = 21, y = 20, width = 8, height = 8 });
        Assert.True((await ToolValueAsync(bridge, "finish_edit", new { })).GetProperty("finished").GetBoolean());
        var after = await ToolValueAsync(bridge, "sample_pixel", new { x = 24, y = 23 });
        // Transformed selection interpolation can round the original opaque red by one byte.
        string argb = after.GetProperty("color").GetString();
        Assert.InRange(Convert.ToInt32(argb.Substring(1, 2), 16), 254, 255);
        Assert.InRange(Convert.ToInt32(argb.Substring(3, 2), 16), 254, 255);
        Assert.EndsWith("0000", argb);
        await ToolValueAsync(bridge, "history", new { action = "undo" });
        var undone = await ToolValueAsync(bridge, "sample_pixel", new { x = 24, y = 23 });
        Assert.Equal("#00000000", undone.GetProperty("color").GetString());

        var baseline = await ToolValueAsync(bridge, "get_state", new { });
        await ToolValueAsync(bridge, "draw_text", new { x = 2, y = 4, text = "Draft", size = 12, finish = false });
        await ToolValueAsync(bridge, "update_text", new { text = "Not committed", x = 5 });
        var staged = await ToolValueAsync(bridge, "get_state", new { });
        Assert.Equal("Text", staged.GetProperty("pendingEdit").GetProperty("name").GetString());
        Assert.True((await ToolValueAsync(bridge, "cancel_edit", new { })).GetProperty("canceled").GetBoolean());
        var canceled = await ToolValueAsync(bridge, "get_state", new { });
        Assert.Equal(JsonValueKind.Null, canceled.GetProperty("pendingEdit").ValueKind);
        Assert.Equal(baseline.GetProperty("historyIndex").GetInt32(), canceled.GetProperty("historyIndex").GetInt32());
    }

    [AvaloniaFact]
    public async Task Editor_Palette_Layers_And_Effects_Route_Through_Production_Bridge()
    {
        await using var bridge = await McpBridgeTestFixture.StartAsync(RequireBridge());
        await InitializeAsync(bridge, CurrentProtocol);
        await WaitForEditorAsync(bridge);

        var invalidUnion = await bridge.RequestAsync("tools/call",
            new { name = "set_editor", arguments = new { primary = true } });
        Assert.Equal(-32602, invalidUnion.GetProperty("error").GetProperty("code").GetInt32());
        var options = await ToolValueAsync(bridge, "set_editor", new { tool = "Paintbrush", primary = "#FF0000" });
        Assert.Equal("#FFFF0000", options.GetProperty("primary").GetString());
        var palette = await ToolValueAsync(bridge, "get_palette", new { });
        Assert.Equal("Default", palette.GetProperty("name").GetString());
        var plugins = await ToolValueAsync(bridge, "list_plugins", new { });
        Assert.Equal(JsonValueKind.Array, plugins.GetProperty("plugins").ValueKind);

        await ToolValueAsync(bridge, "new_image", new { width = 32, height = 24, transparent = true });
        await ToolValueAsync(bridge, "add_layer", new { name = "Ink" });
        await ToolValueAsync(bridge, "set_layer", new { alphaLock = true, clipped = true });
        var state = await ToolValueAsync(bridge, "get_state", new { });
        var ink = state.GetProperty("layers")[1];
        Assert.True(ink.GetProperty("alphaLock").GetBoolean());
        Assert.True(ink.GetProperty("clipped").GetBoolean());
        await ToolValueAsync(bridge, "edit_layers", new { action = "delete" });

        var effects = await ToolValueAsync(bridge, "list_effects", new { });
        var invert = effects.EnumerateArray().Single(entry => entry.GetProperty("name").GetString() == "Invert Colors");
        var id = invert.GetProperty("id").GetString();
        Assert.Empty((await ToolValueAsync(bridge, "list_effects", new { pluginId = "nonexistent.test.package" })).EnumerateArray());
        await ToolValueAsync(bridge, "draw_gradient", new
        {
            start = new { x = 8, y = 8 }, end = new { x = 9, y = 8 },
            mode = 3, first = "#FF0000", second = "#0000FF",
        });
        var far = await ToolValueAsync(bridge, "sample_pixel", new { x = 28, y = 12 });
        Assert.Equal("#FF0000FF", far.GetProperty("color").GetString());
        await ToolValueAsync(bridge, "apply_effect", new { effect = id, values = Array.Empty<double>() });
        var inverted = await ToolValueAsync(bridge, "sample_pixel", new { x = 28, y = 12 });
        Assert.Equal("#FFFFFF00", inverted.GetProperty("color").GetString());
        var advanced = await ToolValueAsync(bridge, "set_adjustment", new { effect = id, create = true });
        Assert.Equal(1, advanced.GetProperty("index").GetInt32());
    }

    [AvaloniaFact]
    public async Task Plugin_Rescan_Uses_Only_An_Isolated_Catalog()
    {
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-mcp-plugin-catalog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        // Start in safe mode against a scratch catalog with no approved plugins.
        PaintClone.PluginHost.Load(root, true, new System.Collections.Generic.HashSet<string>());
        try
        {
            await using var bridge = await McpBridgeTestFixture.StartAsync(RequireBridge());
            await InitializeAsync(bridge, CurrentProtocol);
            await WaitForEditorAsync(bridge);
            Assert.Equal(0, (await ToolValueAsync(bridge, "detect_plugins", new { })).GetProperty("count").GetInt32());
            string package = Path.Combine(root, "invalid-fixture");
            Directory.CreateDirectory(package);
            File.WriteAllText(Path.Combine(package, "plugin.json"), "{");
            // Safe mode must suppress discovery, even when automation requests a rescan.
            Assert.Equal(0, (await ToolValueAsync(bridge, "detect_plugins", new { })).GetProperty("count").GetInt32());
            // Turn off safe mode only for this scratch catalog. A custom root reads no saved grants,
            // the explicit grant set is empty, and the package is only inert metadata.
            PaintClone.PluginHost.Load(root, false, new System.Collections.Generic.HashSet<string>());
            Assert.Equal(1, (await ToolValueAsync(bridge, "detect_plugins", new { })).GetProperty("count").GetInt32());
            var listed = await ToolValueAsync(bridge, "list_plugins", new { });
            var info = FirstItem(listed.GetProperty("plugins"));
            Assert.False(info.GetProperty("enabled").GetBoolean());
            Assert.Contains("Invalid package", info.GetProperty("status").GetString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            PaintClone.PluginHost.Load(root, true, new System.Collections.Generic.HashSet<string>());
        }
    }

    [AvaloniaFact]
    public async Task Brush_Uses_Current_Color_And_Spacing_And_Tab_Switch_Commits_A_Draft()
    {
        await using var bridge = await McpBridgeTestFixture.StartAsync(RequireBridge());
        await InitializeAsync(bridge, CurrentProtocol);
        await WaitForEditorAsync(bridge);
        await ToolValueAsync(bridge, "new_image", new { width = 32, height = 32, transparent = true, name = "scratch" });
        await ToolValueAsync(bridge, "set_editor", new { brushSize = 4, hardness = 100, primary = "#FF0000" });
        var points = new[] { new { x = 4, y = 4 }, new { x = 20, y = 4 } };
        await ToolValueAsync(bridge, "paint_stroke", new { points, spacing = 400, antialias = false });
        Assert.Equal("#FFFF0000", (await ToolValueAsync(bridge, "sample_pixel", new { x = 4, y = 4 })).GetProperty("color").GetString());
        Assert.Equal("#00000000", (await ToolValueAsync(bridge, "sample_pixel", new { x = 12, y = 4 })).GetProperty("color").GetString());
        await ToolValueAsync(bridge, "paint_stroke", new { points, spacing = 1, antialias = false });
        Assert.Equal("#FFFF0000", (await ToolValueAsync(bridge, "sample_pixel", new { x = 12, y = 4 })).GetProperty("color").GetString());

        var baseline = (await ToolValueAsync(bridge, "get_state", new { })).GetProperty("historyIndex").GetInt32();
        await ToolValueAsync(bridge, "draw_text", new { x = 2, y = 10, text = "Keep", size = 12, finish = false });
        var state = await ToolValueAsync(bridge, "get_state", new { });
        var index = state.GetProperty("tabs").EnumerateArray().Single(tab => tab.GetProperty("active").GetBoolean()).GetProperty("index").GetInt32();
        await ToolValueAsync(bridge, "select_tab", new { index });
        Assert.Equal(JsonValueKind.Object, (await ToolValueAsync(bridge, "get_state", new { })).GetProperty("pendingEdit").ValueKind);
        await ToolValueAsync(bridge, "select_tab", new { index = 0 });
        await ToolValueAsync(bridge, "select_tab", new { index });
        var committed = await ToolValueAsync(bridge, "get_state", new { });
        Assert.Equal(JsonValueKind.Null, committed.GetProperty("pendingEdit").ValueKind);
        Assert.Equal(baseline + 1, committed.GetProperty("historyIndex").GetInt32());
    }

    [AvaloniaFact]
    public async Task Save_And_Open_Ora_In_A_Temp_Folder_Round_Trips_Through_Tools()
    {
        McpBridgeLaunch launch = RequireBridge();
        await using var bridge = await McpBridgeTestFixture.StartAsync(launch);
        await InitializeAsync(bridge, CurrentProtocol);
        await WaitForEditorAsync(bridge);

        string path = Path.Combine(Path.GetTempPath(), "gmpdt-mcp-parity-" + Guid.NewGuid().ToString("N") + ".ora");
        try
        {
            JsonElement created = await ToolValueAsync(bridge, "new_image",
                new { width = 40, height = 30, transparent = true, name = "ORA scratch" });
            Assert.Equal(40, created.GetProperty("width").GetInt32());

            await CallToolResultAsync(bridge, "paint_stroke", new
            {
                size = 6,
                antialias = false,
                color = "#3366CC",
                points = new[] { new { x = 5, y = 5 }, new { x = 15, y = 5 } },
            });

            JsonElement saved = await ToolValueAsync(bridge, "save_as", new { path });
            Assert.Equal(path, saved.GetProperty("path").GetString());
            Assert.False(saved.GetProperty("exported").GetBoolean());
            Assert.True(File.Exists(path), "save_as should have written the scratch ORA file");

            byte[] header = new byte[4];
            using (FileStream stream = File.OpenRead(path)) stream.ReadExactly(header);
            Assert.Equal(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, header);

            JsonElement reopened = await ToolValueAsync(bridge, "open_image", new { path });
            Assert.Equal(40, reopened.GetProperty("width").GetInt32());
            Assert.Equal(30, reopened.GetProperty("height").GetInt32());
            Assert.Equal(Path.GetFileName(path), reopened.GetProperty("name").GetString());

            JsonElement state = ToolValue(await CallToolResultAsync(bridge, "get_state", new { }));
            Assert.True(state.GetProperty("tabs").GetArrayLength() >= 2, "open_image should add a tab");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
