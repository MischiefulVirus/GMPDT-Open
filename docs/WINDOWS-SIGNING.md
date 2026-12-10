# Windows code signing

GMPDT's current GitHub build does not sign its own Windows executables.
Published SHA-256 checksums identify the release archives. They do not provide
an Authenticode publisher identity. Windows may warn about an unsigned or
unfamiliar download; do not disable Windows protection to install it.

## Maintainer launch checklist

1. Set up a trusted publisher through a code-signing service. The
   [SignPath Foundation](https://signpath.org/) offers free signing for
   qualifying open-source projects, subject to its
   [eligibility and approval terms](https://signpath.org/terms.html).
   Alternatively, see [Microsoft's Windows code-signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options).
   Keep the signing key with the provider, not in the repository or on shared
   runners. Don't use a development or self-signed certificate for public builds.
2. Sign first-party executables built from the reviewed release commit. That
   includes the editor, MCP bridge, update helper, and any Windows launcher
   or installer built by this repository. Keep existing vendor signatures
   intact. Timestamp signatures before producing archive checksums.
3. Verify that the final Windows binaries have valid Authenticode signatures
   from the expected publisher and valid timestamps. Follow the
   [SignTool verification guidance](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool).
   Generate the exact package inventory, ZIP and SHA-256 checksums **after**
   signing. Run the extracted-package smoke test on those published bytes.
4. Publish the actual provider, publisher, and approval roles on this page
   before describing a download as signed. A new signing identity does not
   guarantee an instant [SmartScreen reputation](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation).

No signing provider or signing credentials are configured by the default build.
