# Launch and update troubleshooting

## Find out which copy is running

Open the extracted folder that contains the launcher you used. Its
`BUILD-INFO.txt` identifies the exact commit and platform (`win-x64` or
`linux-x64`). If you keep multiple copies, check that your shortcut points to
that launcher. **Help → Check for Updates…** is available in updater-enabled
builds; in newer builds it opens **Settings → Updates**. Older builds without the
updater need one manual installation.

## Windows: a terminal opens with the editor

The Windows package in [In-App Updates (`unified-b68bd07`)](https://github.com/lowonopsec/GMPDT-Open/releases/tag/unified-b68bd07)
used a console launcher. It can open a blank terminal alongside the editor.
Save your work before closing that window; it can also close the editor.
The startup hotfix changes the Windows editor to a windowed launcher. That
change is not in `unified-b68bd07`. Check the public release notes for your
build rather than assuming an Actions test build has shipped.

Double-click `GMPDT.exe` in the fully extracted app folder. The executable in
the `mcp` subfolder is the separate command-line bridge, not the editor.

## No update message at startup

In `unified-b68bd07`, a startup check that finds nothing newer has no popup.
The check can also be skipped if a startup dialog is open. Use **Help → Check
for Updates…** to check manually. In builds with Settings, use the **Updates**
page to check now, see the last result, or turn off **Check for Updates at Startup**.
Earlier updater builds may show the result in an **Updates:** row under **Help**.
A recovery dialog can defer an update offer. With startup checks enabled, the app
does not download, install, or restart without your approval.

If manual checking fails, retry when your connection to GitHub is available
or use the [public releases page](https://github.com/lowonopsec/GMPDT-Open/releases/latest).

## 2.1.1 reports “No newer update”

If the dialog shows `unified-6d9cdbe`, install the latest release manually
once. The updater requires the new build to descend from the installed
commit, and that 2.1.1 build predates a repository history rewrite. Another
check in 2.1.1 will not fix it. Follow the fresh-folder steps below; keep
the old folder until the new build opens. Later releases on the current
history can use the updater again.

## Switch to a newer portable package

1. Save open work and close the editor. Download the archive for your platform
   from the [README download links](../README.md#downloads), not a
   GitHub-generated source archive. Pick a download with **.NET included**
   if you do not already have the matching runtime.
2. Extract the whole archive into a **new folder**. Do not run it from inside
   the ZIP, copy just the executable, or extract over an older build. Keep
   projects, notes, and your own files outside the app folder.
3. Launch the extracted copy and update any shortcuts. Keep your old copy
   until the new one opens and you have verified an important project.

In-place updating needs a writable location and an intact portable folder
containing only the release files. If in-place updating isn't offered, the
manual steps above still work. They do not replace projects or settings stored
outside the application folder.

## Linux: the launcher can't find .NET

### Easiest fix: use the download with .NET included

Get the **Linux (x86_64)** download from the [README](../README.md#linux-x86_64).
Its filename ends in `-linux-x64-with-runtime.tar.gz`. Extract the whole archive
into a new folder and run the **top-level** `./GMPDT` inside the extracted
`GMPDT` directory. Do not run the executable inside `app/` directly: the
top-level launcher uses the private `runtime/` folder. No system .NET or SDK
installation is needed. The bundle still needs a glibc-based x86_64 Linux
desktop with its usual graphics and font libraries.

### If you want to keep the smaller download

The archive without `-with-runtime` needs the x64 **.NET 10 Runtime,
10.0.15 or newer**. A runtime installed under your home directory, for
example on CachyOS, may not be visible to the launcher:

~~~sh
"$HOME/.dotnet/dotnet" --list-runtimes
env DOTNET_ROOT="$HOME/.dotnet" ./GMPDT
~~~

Run the launch command from the extracted GMPDT folder. Look for
`Microsoft.NETCore.App 10.0.x` in the list, with x at least 15. If you also opt
into native Wayland, use:

~~~sh
env DOTNET_ROOT="$HOME/.dotnet" GMPDT_BACKEND=wayland ./GMPDT
~~~

If native Wayland is the problem, first retry the default launcher without
`GMPDT_BACKEND=wayland`. See [rendering options](UI-RENDERER.md) for display and
GPU troubleshooting.

## Share a useful, non-sensitive bug report

Include the `Commit` and `Runtime` lines from `BUILD-INFO.txt`, your OS, whether
you launched the editor directly or from a shortcut, what you expected, and
the exact error or the result under **Settings → Updates**. For a rendering
issue, include the relevant line from **Settings → Graphics → Graphics Diagnostics…**. Reproduce issues with
a new blank image when possible. On newer builds, **Copy Diagnostic Report** copies build, platform, runtime, and rendering details without uploading them. Review the report before sharing. Crop unrelated parts of screenshots and
redact usernames, home paths, project names, and credentials. Do not upload
your installed app folder, personal artwork, or an environment-variable dump.
