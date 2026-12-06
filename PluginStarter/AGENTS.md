# PaintClone plugin starter

Read PAINTCLONE-PLUGIN-SDK.md before changing this project. Compile against the supplied PaintClone.PluginSdk.dll and target .NET 8. Use the starter's renderer signatures and register effects with stable IDs.

- Update plugin.json so the package ID, assembly filename, and fully qualified entry type match the project.
- Keep processing deterministic and cancellation-aware. Preserve alpha when the effect should leave transparency intact.
- Run Build-Plugin.ps1. If you can use the local PaintClone MCP bridge, verify list_plugins, list_effects, apply_effect, sample_pixel or get_preview, and undo in a disposable document.
- Report the package folder, the stable effect IDs, and any tests you could not run.
