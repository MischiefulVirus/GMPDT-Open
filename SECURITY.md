# Security policy

Report suspected vulnerabilities privately through [GitHub private vulnerability reporting](https://github.com/lowonopsec/GMPDT-Open/security/advisories/new), if available. If it is unavailable, contact [the maintainer](https://github.com/lowonopsec) privately for a reporting channel. Use a synthetic image or project and redact tokens, paths and personal data. Include the build SHA, steps to reproduce, and the boundary you believe was crossed.

Reports are triaged against current `main` and the latest release. Historical development builds are unsupported.

## Windows and Linux trust boundaries

- **Local automation:** GMPDT MCP is off by default. It uses a current-user-only
  Windows named pipe or a local Unix-domain socket. It is not a sandbox or an
  authorization boundary between programs running as the same user. A connected
  client can inspect open documents, read or write files the editor can access,
  and change artwork. Enable it only for trusted local sessions and turn it off
  when finished. See [MCP setup and limits](docs/MCP.md).
- **Plugins:** Approved plugins run in the editor process with the editor's
  permissions. Approval is not a sandbox. Install packages only from sources
  you trust, and remove approval before replacing a plugin with an unfamiliar
  package. Do not enable a plugin based on its name or description alone.
- **Updates:** The portable updater installs only when you approve the update
  and restart. It verifies the package against the official GitHub release
  metadata and SHA-256 checksum file. Both come from the same GitHub repository;
  this is not independent code signing. Use the
  [official release page](https://github.com/lowonopsec/GMPDT-Open/releases/latest)
  if you need to install manually.

For QA, use disposable projects and isolated app folders. Verify that failures
leave the original file or installation intact, and keep test fixtures free of
accounts, credentials, and personal documents.
