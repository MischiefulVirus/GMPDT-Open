# Runtime-included downloads

These are additional Windows x64 and Linux x64 packages. They do not change the smaller, framework-dependent downloads or their updater. Get the public packages from the [README download section](../README.md#downloads).
On a versioned release, these downloads carry the version in the filename (for
example, `GMPDT-v2.1.1-linux-x64-with-runtime.tar.gz`).

| File | How to use it |
| --- | --- |
| `GMPDT-setup-win-x64.exe` | Run the per-user Windows installer. Open the GMPDT entry in Start. No administrator privileges or separate .NET 10 install are required. |
| `GMPDT-win-x64-with-runtime.zip` | Extract **all** files to a new folder, then double-click the **top-level** `GMPDT.exe`. |
| `GMPDT-linux-x64-with-runtime.tar.gz` | Extract the archive to a new folder; run the **top-level** `./GMPDT`. A glibc-based Linux desktop and its normal graphics/font libraries are still required. |

Put your projects outside the application folder. The installer refuses to overwrite nonempty folders. Its default location is a new per-edition folder, so you can try the new version while keeping the old one. Uninstall the edition in Windows Settings → Apps, or remove your extracted portable folder. User data and unknown files are not intentionally removed.

**What updates?** Help → Check for Updates updates the editor in `app/` using the existing verified portable updater. It does not update the private runtime in `runtime/`. When Microsoft ships a relevant .NET 10 security patch, install or extract a freshly built runtime-included package into a new folder, check `RUNTIME-INFO.txt` for its runtime version, and switch shortcuts. Putting an old runtime-included archive back on your PC does not install the patch. Users who want their OS/package manager to service .NET should choose the smaller standard download.

For MCP clients, set the command to the full path of `runtime/dotnet` (Windows: `runtime\dotnet.exe`), and the first argument to the full path of `app/mcp/GMPDT.Mcp.dll`. This also works when no system runtime is installed.

## Maintainer release handoff

1. Run **Unified GMPDT Windows and Linux** on the exact release commit. A successful portable job produces its original `gmpdt-candidate-<rid>-<sha>` and a separate `gmpdt-offline-<rid>-<sha>` artifact. Actions artifact ZIPs are containers, not end-user downloads: extract them before publishing.
2. Require both native offline steps to pass. Each opens a named PNG using the outer launcher, interrogates the editor through MCP, and checks .NET's host trace for its private runtime path. Windows also exercises setup into an empty folder, rejection of a nonempty folder, and uninstall preserving an unknown file.
3. Verify both offline SHA-256 manifests against the actual files. On Linux use `sha256sum -c SHA256SUMS-offline-linux-x64.txt`; on Windows compare `Get-FileHash -Algorithm SHA256` for each named file. Verify `RUNTIME-INFO.txt` has the matching editor commit/platform, selected stable .NET 10 version, official download URL and SHA-512. The builder checks Microsoft's [release metadata](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json) before extracting any runtime. Both the original app notices and Microsoft's full runtime archive notices are retained.
4. The candidate workflow does not publish. To publish after verifying the
   candidate, run the explicit **Release** workflow for the intended commit
   with a new version, or push the intended semantic-version tag. It builds and
   tests again before uploading. The `vX.Y.Z` release has versioned installer,
   portable and runtime-included filenames with its own `SHA256SUMS.txt`. The
   matching `unified-<commit>` release keeps the portable filenames and
   checksums expected by the in-app updater. Match the archive and checksum
   file from the same release; the alias does not carry the runtime-included
   archives. Do not replace assets under an existing version with another
   build.
5. **Signing is separate.** This build does not Authenticode-sign GMPDT. Hashes verify file integrity, not a trusted Windows publisher. A release signing pipeline requires a maintainer-controlled, trusted code-signing identity (or a managed signing service), signing and timestamping before final hash creation, and verification of the final binaries/installer. See [Microsoft’s code-signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options). Do not tell users to disable SmartScreen. Never store a signing private key in the repository.

The bundle takes a current stable 10.0.x runtime, at least 10.0.15. For a planned rebuild with an exact version, the packer also accepts `--runtime-version 10.0.x` (replace x with the patch number). A refresh of runtime-only bits must still be distributed as a new build; do not change files underneath an existing release checksum.
