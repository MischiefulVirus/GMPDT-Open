# Unified Avalonia editor: Windows and Linux QA builds

The same `src/Gmpdt.Desktop/Gmpdt.Desktop.csproj`, canvas, and document engine build for both
`win-x64` and `linux-x64`. The **Avalonia Windows and Linux preview** workflow on
`linux-port` runs the shared headless tests on both host platforms. Portable QA archives are only built
after a manual workflow run; a normal push only uploads test results. The
current WinForms build and release workflows remain the Windows reference. A green headless
run checks the shared code, not native dialogs, clipboard, IME, drag-and-drop, or visual parity.

## Try an Actions artifact

Download and fully extract the inner ZIP for Windows or the inner tar.gz for Linux. Use an
x64 operating system with the **.NET 10 Runtime** installed. This preview does not require
WinForms or the Windows Desktop Runtime; it does require the platform's ordinary desktop
and native graphics libraries. Keep the surrounding DLLs in the same folder as the launcher.

- **Windows:** launch `GMPDT.exe`. The Windows apphost is renamed in the archive only. The
  managed assembly is still `GMPDT.Linux.dll`, and the old WinForms build remains separate.
- **Linux:** launch `./GMPDT.Linux` or `dotnet GMPDT.Linux.dll`. The tar archive preserves
  the launcher's executable bit. Linux uses its normal Avalonia backend by default. Set
  `GMPDT_BACKEND=wayland` in an active Wayland session to opt in to the native Wayland path.

The short-lived CI archives are editor-only, not installers or GitHub Release assets.
They are for testing the shared editor and the ORA/PNG/JPEG/BMP workflows. They intentionally
exclude **Magick.NET native delegates** from the development dependency graph. GIF/TIFF
encoding and other operations that use those delegates may fail; their menu entries can
still appear. This is a packaging limitation, not a claim of file-format parity. The
headless tests run before that exclusion, against the normal development dependencies.

Each archive identifies its exact commit and includes matching first-party source and
the repository's notices. Do not promote these developer artifacts to a public release.
Before shipping a unified installer, verify full native workflows on both OSes and complete
a release-specific review of licensing and redistribution for the dependency graph. See
[licensing](LICENSING.md) and the [WinForms parity ledger](WINFORMS-PARITY.md).

## Build or test from source

On the target operating system, from the repository root:

```text
dotnet test tests/Gmpdt.UiTests/Gmpdt.UiTests.csproj -c Release
dotnet publish src/Gmpdt.Desktop/Gmpdt.Desktop.csproj -c Release -r win-x64 --self-contained false
dotnet publish src/Gmpdt.Desktop/Gmpdt.Desktop.csproj -c Release -r linux-x64 --self-contained false
```

Choose the matching publish line for your OS. These local developer publishes restore the
full dependency graph and retain the original `GMPDT.Linux` apphost name. The test results
and commercial release workflows are independent from these developer builds.
