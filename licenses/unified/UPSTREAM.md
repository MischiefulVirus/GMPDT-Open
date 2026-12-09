# Additional publisher texts for unified builds

The release-notice collector consumes the resolved desktop and MCP NuGet graphs.
It copies exact bundled texts from each shipped package and fails if a required text
is missing. The following transitive dependencies publish a license expression in
their NuGet metadata but require supplemental attribution text from their pinned source.
These files are unmodified publisher text, not an independent legal assessment.

| File(s) | Source |
|---|---|
| Avalonia-12.2.1-LICENSE.md and Avalonia-12.2.1-NOTICE.md | [Avalonia repository at the NuGet source commit](https://github.com/AvaloniaUI/Avalonia/tree/f82550b9cd828c89a362de308cf57e433b6f147f), `licence.md` and `NOTICE.md` |
| Avalonia.BuildServices-12.0.0-LICENSE.txt | [Avalonia.BuildServices source LICENSE](https://github.com/AvaloniaUI/Avalonia.BuildServices/blob/685c3525eec51a4e96903c1b163b5a0c6aaf2709/LICENSE) |
| MicroCom.Runtime-0.11.7-LICENSE.txt | [MicroCom source LICENSE](https://github.com/kekekeks/MicroCom/blob/cd2fa3c89525fbe7b46bd13f9ec8c77bd829e815/LICENSE) |
| NWayland-0.11.0-LICENSE.md | [NWayland source licence.md](https://github.com/kekekeks/NWayland/blob/2c37c6f84c45e2e0428221b24ff486187e8ae873/licence.md) |
| Tmds.DBus.Protocol-0.94.1-COPYING.txt | [Tmds.DBus source COPYING](https://github.com/tmds/Tmds.DBus/blob/b4a7fed0b878f74cb54f7cca84d2889af4e596ba/COPYING) |
| Inter-3.019-OFL.txt | [Inter source LICENSE.txt](https://github.com/rsms/inter/blob/0a5106e0b/LICENSE.txt); the embedded TTF declares version `3.019;git-0a5106e0b` and SIL OFL 1.1 in its name table |
| dotnet-apphost-10.0.15-LICENSE.txt and dotnet-apphost-10.0.15-THIRD-PARTY-NOTICES.txt | [.NET Runtime v10.0.15 source](https://github.com/dotnet/runtime/tree/v10.0.15), `LICENSE.TXT` and `THIRD-PARTY-NOTICES.TXT`. Text matches the corresponding Windows x64 NuGet host pack after line ending normalization; on-platform host packs from the SDK may not include these files. |

SkiaSharp, HarfBuzzSharp, their native packages, and ANGLE contain publisher-supplied
texts in the actual NuGet archives. The collector requires those archives to be intact.
QRCoder's attribution is already present in `licenses/third-party`.
