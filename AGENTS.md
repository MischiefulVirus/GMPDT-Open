# AGENTS.md

Never add yourself as ``Co-Authored-By``

## What to preserve

- GMPDT is one Avalonia editor for Windows and Linux. Work in
  [src/Gmpdt.Desktop](src/Gmpdt.Desktop); keep reusable editing algorithms in
  the shared engine, including [Gmpdt.Core](src/Gmpdt.Core) and
  [Gmpdt.Drawing](src/Gmpdt.Drawing). Preserve the legacy WinForms source
  as a reference; don't start a second platform-specific editor.
- Use WinForms and [the parity checklist](docs/WINFORMS-PARITY.md) to check
  established behavior. Keep familiar tools, menu actions, shortcuts and
  defaults working. Add flexibility through optional layouts and settings,
  not by moving or replacing existing workflows without a reason.
- Prioritize data safety, responsive editing and Windows/Linux support. Keep
  active document, layer, selection, undo, cancel and live-preview behavior
  consistent. After an async picker or confirmation, recheck the original
  target before editing. Failed saves and exports must leave existing data
  intact. Preserve the ability to reopen older projects.
- For brush, pen and effect changes, test actual strokes or output pixels,
  not just whether the UI opens. Keep CPU fallbacks and measure GPU changes
  before expanding their scope. Report UI rendering, effect compute and
  physical tablet results separately. Headless tests do not prove native
  Wayland, driver, GPU or tablet behavior.

## Build and test

Use the .NET SDK pinned by [global.json](global.json). From the repo root:

```sh
dotnet build src/Gmpdt.Desktop/Gmpdt.Desktop.csproj -c Release
pwsh ./scripts/test-focused.ps1 -List
pwsh ./scripts/test-focused.ps1 -Area brushes
pwsh ./scripts/test-focused.ps1 -Class LayerVisibilityEyeTests
```

- Reproduce bugs when practical and add a focused regression using disposable
  projects or synthetic assets. Run the smallest relevant class or area as
  you iterate. Use `-Plan` to check selection and `-NoBuild` only for
  current binaries. See [CONTRIBUTING.md](CONTRIBUTING.md).
- For UI changes, check the actual interaction, including focus, keyboard
  and cancel/undo where relevant. Update the [illustrated user guide](docs/user-guide/README.md)
  when steps or controls change. Use real, reproducible screenshots of
  synthetic or redistribution-cleared artwork, and annotate them when it
  helps someone find a control.
- For MCP changes, keep [the tool schema](Mcp/tools.json), [the tool reference](docs/MCP.md)
  and [the smoke test](tests/McpSmoke.ps1) in sync. Test on a disposable
  editor session. Never claim a test passed if it was skipped or not run.

## Git, CI and releases

### Commit identity

- Use local Git in the maintainer-authorized GMPDT checkout. For project
  work the maintainer authorizes you to commit on their behalf, set the
  repository-local identity below. Do not modify global Git settings.

  ```sh
  git config --local user.name "MischiefulVirus"
  git config --local user.email "70608115+MischiefulVirus@users.noreply.github.com"
  ```

- Commit with local `git commit`, and push through the maintainer's existing
  GitHub session for `lowonopsec` (account ID `70608115`). An author email
  sets credit; it does not authenticate a push. Check the effective author
  and committer with `git var GIT_AUTHOR_IDENT` and `git var GIT_COMMITTER_IDENT`
  before committing. Before pushing, inspect all outgoing commits for both
  identities and any trailers. After pushing, verify GitHub associates the
  new commit with the maintainer account.
- Do not use a service or agent account to create or push commits. Do not
  add agent names, attribution banners, or agent `Co-authored-by` trailers
  to commit messages. Don't use hosted commit paths that add them
  automatically. Preserve existing human and third-party credit and licenses.
- If the authorized checkout or sign-in is unavailable, leave the work as
  a patch or uncommitted changes and report the blocker. Don't switch to
  a bot identity. Don't rewrite or force-push published history to fix credit.

### Integration and releases

- Keep changes scoped. Use a separate `candidate/<topic>` branch for
  integration work. Before updating `main`, verify that the exact candidate
  is based on the current `main` and contains only the intended changes.
  Fast-forward only; never force-push or rewrite public history.
- Require the [Windows/Linux workflow](.github/workflows/avalonia-cross-platform.yml)
  to pass on the candidate SHA. Check all ten jobs (four development shards
  and portable per platform) and the four matching Windows/Linux portable
  and offline package artifacts. Focused local tests are not a replacement.
- Remove a branch only after verifying its exact tip is already merged and
  it has no open review, active build, protection or known dependents.
- Merging is not permission to publish. Publish only when the maintainer
  explicitly asks, from the exact verified commit, via
  [Release](.github/workflows/release.yml). Keep Windows Setup, the
  runtime-included Linux download and checksums usable. The versioned
  release and the updater alias intentionally point to the same build;
  do not publish an extra build to replace the alias. See
  [packaging](docs/AVALONIA-PACKAGING.md) and [update behavior](docs/LAUNCH-AND-UPDATES.md).

## Plugins, codecs and security

- Follow [SECURITY.md](SECURITY.md). Preserve local-only, opt-in MCP and
  content-bound plugin approval. An approved in-process plugin is not
  sandboxed. Keep codec worker boundaries and the portable fallback;
  see [codec IPC](docs/CODEC-IPC.md) and [codec packs](docs/CODEC-PACKS.md).
- The Exchange is separate from the desktop app. Keep its uploads
  data-only and open-source with a public source link and license.
  Official packs can skip manual review, not scanning or quarantine.
  If scanning is unavailable, keep intake closed rather than bypassing it.
- Track the source and license of code, dependencies and shipped assets,
  including themes, palettes, brushes, icons and screenshots. See
  [licensing and provenance](docs/LICENSING.md). Keep credentials,
  private files and personal metadata out of commits and fixtures.
