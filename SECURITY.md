# Security policy

Report suspected vulnerabilities privately through [GitHub private vulnerability reporting](https://github.com/MischiefulVirus/GMPDT-Open/security/advisories/new), if available. If it is unavailable, contact [the maintainer](https://github.com/MischiefulVirus) privately for a reporting channel. Use a synthetic image or project and redact tokens, paths and personal data. Include the build SHA, steps to reproduce, and the boundary you believe was crossed.

Reports are triaged against current `main` and the latest release. Historical development builds are unsupported.

MCP is opt-in and exposes the editor to programs running as the same Windows user. A connected client may inspect open documents, read and write accessible local files through editor tools, and change artwork. The named pipe is not a sandbox or an authorization boundary between same-user programs. Enable it for trusted local sessions. Plugins run in-process with the editor user's permissions and require editor approval. Do not enable a package unless you trust its code and source.
