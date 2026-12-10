# Codec worker IPC protocol (version 1) and process isolation

Third-party codec code **never runs in the GMPDT process** — not during
install, package preview, descriptor validation, decoding or encoding.
For every installed package the host starts one `GMPDT.CodecWorker`
process (shipped with GMPDT, contains no codecs itself), loads the
plugin assembly *inside that process*, and exchanges length-framed
messages over its stdin/stdout pipes (`src/Gmpdt.CodecSdk/CodecIpc.cs`).

## Framing

```
[u32 LE headerLength][header UTF-8 JSON][u64 LE payloadLength][payload]
```

Headers ≤ 64 KiB, payloads ≤ 128 MiB. stdio of the worker is protocol
only: console output is discarded, stderr goes to a log file in the
worker’s sandbox directory.

## Operations (header JSON)

| Op | Request header | Payload | Response header | Response payload |
| --- | --- | --- | --- | --- |
| `ping` | `{"op":"ping","protocol":1}` | — | `{"op":"pong","protocol":1}` | — |
| `list` | `{"op":"list"}` | — | `{"op":"codecs","protocol":1,"pluginApi":"1.0","codecs":[{id,displayName,extensions,exportExtensions,canDecode,canEncode,alpha,conversionNote}]}` | — |
| `validate` | `{"op":"validate","codec","width","height",limits…}` | — | `{"op":"ok"}` | — |
| `decode` | `{"op":"decode","codec",limits…}` | input file bytes | `{"op":"image","width","height"}` | RGBA bytes |
| `encode` | `{"op":"encode","codec","width","height",limits…}` | RGBA bytes | `{"op":"bytes"}` | encoded file bytes |
| `shutdown` | `{"op":"shutdown"}` | — | (process exits) | — |

Errors are `{"op":"error","errorType","message"}` with no payload. The
host enforces the same `CodecLimits` before and after every call.

Worker reuse: one worker per package, one in-flight request at a time,
started lazily and kept alive across calls. On a crash (EOF/broken pipe)
the host kills and restarts the worker and retries the call once
(decode/encode are pure functions of their input bytes); timeouts are
not retried. If the worker cannot start, codec calls fail with a clear
error — there is **no in-process fallback**.

## OS restrictions actually enforced

| Guarantee | Windows | Linux |
| --- | --- | --- |
| Process separation (plugin code never in host process) | ✅ worker process | ✅ worker process |
| Crash/hang containment (host survives; worker killed + restarted) | ✅ job kill-on-close, host timeout (default 30 s) | ✅ host timeout + process kill |
| Memory limit | ✅ Job Object job-memory limit (default 1024 MiB, `GMPDT_CODEC_WORKER_MEMORY_MB` env override at host level) | ⚠️ not enforced by default (`prlimit --as` breaks the .NET runtime’s VA reservations; cgroup-based limits via systemd are a follow-up) |
| CPU/time limit | ✅ host timeout kills the job | ✅ host timeout; `prlimit --cpu` applied when available |
| Filesystem writes outside sandbox | ✅ low-integrity token: writes to medium-integrity locations (e.g. user profile) are denied; sandbox temp dir is integrity-labeled and writable | ⚠️ process runs with your UID; only the working directory + scrubbed environment constrain it (Landlock/seccomp follow-up) |
| Filesystem reads | ⚠️ low integrity can still read world-readable files (e.g. other files in %TEMP%); plugin dir + runtime dirs must be readable to run | ⚠️ your UID’s read access |
| Network egress | ⚠️ **not blocked** at low-integrity level (AppContainer would block it; see Limitations) | ⚠️ not blocked |
| Environment | ✅ scrubbed in-worker before plugin load (allowlist + sandbox TEMP/TMP); host-launched fallback path scrubs at launch | ✅ same worker-side scrub |
| Child processes | Job Object caps active processes (16), kill-on-close covers grandchildren (native codec helpers) | timeout kill of the worker; grandchildren rely on the plugin’s own hygiene |

This is **process isolation with kernel resource limits, not a complete
sandbox**. A malicious codec can still read files your account can read,
use the network on Windows/Linux at the levels above, and consume CPU
until the host timeout. Treat installed packages as trusted code (the
install dialog says so); the controls here bound accidents and casual
escapes, and keep a crashing codec from taking the editor down.

Verified by `Gmpdt.CodecTests` “worker isolation” checks on Windows:
profile-write denial, sandbox write allowed, memory-hog failure under
the job limit, infinite-loop timeout kill + recovery, FailFast crash +
recovery, 1×1 IPC decode ≈ 0.2 ms/op. Linux enforcement paths are
implemented but **unverified** in CI here.

## Limitations / follow-ups

- Windows AppContainer launch (would block network + most reads) is not
  implemented; the launcher falls back to low-integrity + Job Object and
  records the level per plugin (`SandboxLevelFor`).
- Linux filesystem/network confinement (Landlock, bubblewrap, systemd
  scope memory caps) is not implemented.
- Shared-memory buffers would reduce copies for very large images; the
  current pipe protocol makes one kernel copy each way (measured
  1×1 decode ≈ 0.2 ms/op; multi-megapixel images are bandwidth-bound
  but unaffected functionally).
