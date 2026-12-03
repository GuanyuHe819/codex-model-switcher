# Existing project audit and local acceptance

| Area | Observed in the existing 2.1 version | Universal manager |
| --- | --- | --- |
| Build | WinForms C#, Windows .NET Framework compiler and embedded ICO. No NuGet packages. | Keeps the native toolchain and one-executable distribution. |
| Configuration and login | Hard-coded model choices, a line editor, an official snapshot and DeepSeek-specific login/catalog settings. | Registry-based choices, conservative TOML validation, restorable managed spans and scoped compatibility for DeepSeek. |
| Credentials | Current-user DPAPI blob and local auth helper. | Endpoint-bound per-provider DPAPI keys and migration from the prior DeepSeek blob. |
| Backups | Plain TOML copies and in-window undo. Older backups can contain sensitive settings already present in the original file. | Encrypted byte-for-byte history, guarded replacement, rollback and undo. Old backups remain separate. |
| Launch | Store process identity and a quiet period following exit. The earlier popup was consistent with a desktop lifecycle race. | Retains process gating, adds launcher discovery and a configurable EXE, checks again at launch and never kills the desktop process. |
| UI and shortcut | Generated arrow icon. The 150% status-label problem was fixed in 2.1. The original shortcut points to that working EXE. | Reuses the icon, lays out status in its own row and leaves the existing shortcut intact. |
| Private data and rights | Runtime paths are derived from user directories. The supplied source did not show bundled third-party components. The icon is the previous generated asset. No original Git history was available. | Source package excludes local runtime data and old archives. MIT is staged for owner review before any public distribution. |

The full 2.1 source directory, runnable EXE, icon and ZIP were copied before modification. The installed and backup EXEs have identical SHA-256 hashes. The private backup is separate from the publication candidate.

Sources for the earlier launcher issue and icon provenance. [Windows issue #62722](https://github.com/openai/codex/issues/62722) · [OpenAI Terms of Use](https://openai.com/policies/terms-of-use/)

## Local acceptance

| Test | Result |
| --- | --- |
| New profile, official → custom → official, two providers, two models under one provider | Passed on the current Windows host with separate temporary stores. |
| Registry add, duplicate, model and provider validation, delete, sanitized export | Passed through registry routines. |
| DPAPI, endpoint binding, legacy migration and executable auth helper | Passed with a synthetic key. |
| Malformed TOML, no-op, interrupted write, backup integrity, rollback and external edits | Passed. Generated TOML also checked with Python's `tomllib`. |
| Current Codex configuration | Read-only copy accepted; MCP statements preserved; original file unchanged. |
| Connectivity, auth rejection, route, quota, network error, Responses, SSE, tool and vision | Passed against a synthetic HTTP handler. |
| Launch gate, late process, quiet period and deadline | Passed using simulated process states. Actual desktop restart was not exercised. |
| English UI, light/dark rendering, icon and 150% layout | Rendered and inspected locally. |
| Different Windows computer, real provider keys, GitHub run and code signing | Pending. |

## Release checklist

- [x] Preserve the previous source and working release.
- [x] Package modular code, build workflow, tests, documentation and screenshots.
- [x] Build the local executable, verify the archives and compute SHA-256 hashes.
- [x] Scan the local source and final package for common secret formats and known personal identifiers.
- [ ] Run the workflow and scan all reachable Git history before publishing. The supplied source snapshot has no inherited Git history.
- [ ] Complete a separate Windows installation and live desktop/provider verification.
- [ ] Confirm distribution rights, choose code signing and obtain authorization for a public release.

## Known limits

- Unsupported or ambiguous TOML layouts fail closed. An unmanaged custom setup requires known official settings before this app can snapshot it.
- The app manages user TOML. Workspace overrides and administrative policy may affect the effective configuration. It cannot verify the running model.
- The DPAPI helper needs a Codex build that supports `auth.command`. It has no plaintext fallback. Model picker metadata and Codex-only features vary by provider and client.
- Direct Mode needs Responses. A full gateway, Codex-specific tool replay and end-to-end provider compatibility remain outside this build.
- The binary is unsigned. Portable installation does not transfer credentials or backup access to a different Windows user or PC.
