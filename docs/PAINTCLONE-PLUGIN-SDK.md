# GMPDT plugin SDK v1

Use the starter to build C# filters and image generators for PaintClone. A package can contribute several effects. The editor builds the controls from their definitions and handles previews, selection clipping, alpha lock, and undo. Effects that opt in can also be used non-destructively on a layer or adjustment layer. MCP clients can discover and run the same effects without using the mouse.

## Build and try the starter

Extract `GMPDT.PluginStarter.zip` next to the editor or into a development folder. Install the .NET 10 SDK if it is missing. The starter targets .NET 8 for compatibility with existing SDK consumers. Open PowerShell in the extracted starter folder and run:

```powershell
.\Build-Plugin.ps1
```

The script prints the package folder and its plugin ID. Use the paths printed by the script and the folder containing your installed GMPDT executables to start a separate development instance:

```powershell
$editor = 'C:\path\to\GMPDT.exe'
$root = Join-Path $PWD '.plugins'
& $editor --enable-mcp --plugins-dir "$root" --enable-plugin example.starter
```

Choose **Effects → Example Plugin → Color → Example Tint** or **Effects → Example Plugin → Render → Example Checkerboard**. After rebuilding, use **Settings → Plugins → Manage Plugins… → Detect Plugins** to reload the managed DLLs and refresh the menu. If Windows holds a native dependency open, close the editor before replacing that native file. A separate `--plugins-dir` loads only IDs explicitly enabled on that command line. Pass `--enable-plugin` more than once to test several packages. Launch with `--no-plugins` to bypass startup plugins during recovery.

For regular use, copy the entire package folder under `%LOCALAPPDATA%\PaintClone\Plugins`. Open **Settings → Plugins → Manage Plugins…**, click **Detect Plugins**, check the package, and click **Apply**. The package appears in its own category under **Effects** immediately. The manager shows load and render errors. A checked package ID is trusted across restarts, including after updates. A plugin is executable C# code with your Windows account permissions. Review AI-generated source and dependencies before enabling it. The MCP bridge has read and editing tools for installed effects and has no tool to install or enable DLL packages.

## Package layout

```text
Plugins/
  example.starter/
    plugin.json
    PaintClone.Example.dll
    PaintClone.Example.deps.json
    other dependency files, when required
```

Package folders are direct children of the plugin root. Keep the .NET publish output together, including its dependency metadata. Build a framework-dependent class library and reference the host's `PaintClone.PluginSdk.dll` with `Private="false"`. The starter already does this and includes a copy of the SDK assembly for compilation.

```json
{
  "id": "yourname.example",
  "name": "Your Example",
  "description": "A short description for the plugin manager.",
  "version": "1.0.0",
  "apiVersion": 1,
  "assembly": "YourExample.dll",
  "entryType": "YourExample.MyPlugin"
}
```

Use a lowercase reverse-domain-style ID such as `yourname.image-tools`, using letters, digits, hyphens, and dots. `assembly` is the DLL filename. `entryType` is the fully qualified name of a public class with a parameterless constructor implementing `IPaintClonePlugin`. Implement `Register(IPluginRegistrar registrar)` and call `registrar.AddEffect(definition, render)` for each entry. Define up to 64 effects per package and up to 12 controls per effect.

## Render contract

- `EffectDefinition` takes a lowercase local ID, display name, one menu category, a short description, and parameter definitions. Set `Kind` to `EffectKind.Generator` if the effect creates pixels from scratch. A filter normally reads the input. Both produce an image with the input dimensions.
- `EffectParameter.Integer` and `.Number` create sliders. `.Choice` creates a dropdown and passes a zero-based index to the renderer. `.Color` creates a picker and passes a signed ARGB integer stored in a `double`. Parameter names are unique within each effect. A control named `Seed` with integer bounds gets the editor's randomize button.
- The renderer receives width, height, read-only source pixels, ordered values, and a cancellation token. Fill every pixel of the separate output buffer before returning. Pixels are row-major `0xAARRGGBB` with straight alpha. A 1×1 image is valid. Do not retain the buffers after returning.
- Check cancellation at least once per row or tile and regularly inside expensive stages. The editor can call renderers off the UI thread. Use local state and deterministic output for a given input and seed. If you parallelize, write to disjoint ranges. The SDK leaves CPU SIMD and plugin-owned GPU dependencies available to plugin authors. The starter runs on the CPU.
- Set `SupportsLiveLayers: true` only for effects fast and predictable enough to run during document compositing. Keep the ID and parameter order stable for saved editable effects. For incompatible revisions, add a new effect ID. Missing or failing plugin effects are bypassed while rendering editable layers. Their settings are retained in OpenRaster so a compatible plugin can restore the appearance. Rasterized effects are ordinary image pixels.
- SDK v1 covers same-size raster filters, generators, and opt-in layer effects. GMPDT's existing MCP tools can chain them with layer, selection, gradient, text, and export commands to automate larger workflows.

## Test with AI or scripts through MCP

In your MCP client's stdio configuration, use the full path to `GMPDT.Mcp.exe` as the command. If multiple GMPDT instances are open, pass `--pid` and the development instance's process ID as arguments. The editor must run with `--enable-mcp` or have **Settings → Automation → Enable local MCP control** checked.

```json
{
  "mcpServers": {
    "paintclone": {
      "command": "C:\\path\\to\\GMPDT.Mcp.exe",
      "args": ["--pid", "12345"]
    }
  }
}
```

The bridge also works directly in PowerShell. Run the following from the executables' folder. Use the returned `id` for custom effects. Omitted named parameters use defaults. Choice labels and hex colors are accepted. A complete ordered `values` array also works.

```powershell
.\GMPDT.Mcp.exe --pid 12345 call list_plugins
'{"pluginId":"example.starter"}' | .\GMPDT.Mcp.exe --pid 12345 call list_effects -
'{"width":128,"height":128,"name":"Plugin smoke test","transparent":false}' |
    .\GMPDT.Mcp.exe --pid 12345 call new_image -
'{"effect":"example.starter/tint","parameters":{"Tint":"#FF6633","Strength":0.75,"Mode":"Mix"}}' |
    .\GMPDT.Mcp.exe --pid 12345 call apply_effect -
'{"x":0,"y":0}' | .\GMPDT.Mcp.exe --pid 12345 call sample_pixel -
'{"action":"undo"}' | .\GMPDT.Mcp.exe --pid 12345 call history -
```

In an MCP client, `get_preview` returns the canvas image. Use `sample_pixel` for exact color assertions. Use `set_layer_effect` or `set_adjustment` to test compatible effects non-destructively.

## Prompt to give another AI

> Build a GMPDT SDK v1 plugin for **[describe the effect and desired look]**. Read AGENTS.md and PAINTCLONE-PLUGIN-SDK.md. Start from ExamplePlugin.cs, update plugin.json, and choose a unique package ID. Expose controls for **[settings with ranges and defaults]**. Keep the source alpha unless the effect explicitly changes transparency. Use the supplied render buffers, check cancellation, and avoid external services. Run Build-Plugin.ps1. If GMPDT MCP is available, use a separate development editor to verify registration, run the effect on a disposable image, check a pixel or preview, and verify undo. Return the source, the package folder, a test result, and the effect ID.
