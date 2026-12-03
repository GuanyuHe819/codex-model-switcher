# Product quality review

**Release candidate:** 1.0.0-rc.1  
**Review date:** 2026-12-03  
**Decision:** Ready for local acceptance. Public release verification remains open.

## Preservation and build

The previous 2.1 and 1.0 local releases were copied into a separate Windows Documents backup directory. All four baseline archives passed archive integrity checks. The existing 2.1 EXE and shortcut target were checked before and after the isolated project work. This release has an independent local Git repository and no configured remote.

The build continues to use the Windows .NET Framework compiler. Source, docs, screenshots, a checksum file and the portable binary are provided separately from prior version backups. The clean build and isolated tests exercise the same packaged source. See [architecture](ARCHITECTURE.md) and [original audit](AUDIT.md).

## Interface changes and checks

| Area | Improvement and evidence |
| --- | --- |
| Font and alignment | Segoe UI family, explicit logo/title alignment and horizontally aligned Provider and Model selectors. |
| Action hierarchy | Save Configuration remains the primary action. A separate bottom row keeps the main actions accessible when the preview area shrinks. |
| Themes | Native WinForms windows opened on the review host at 144 DPI in both themes. Windows continues to draw native title bars and standard control affordances. |
| DPI and resizing | Native 150% checked. 100%, 125%, 150% and 200% layouts were also exercised by scaling a real WinForms window's dimensions and fonts off screen. The checks cover action width, aligned inputs and the visible Save button after shrinking. Native 100%, 125% and 200% monitor sessions remain pending. |
| Icons | Original arrow icon is embedded in the EXE. Native window icon retrieval passed. A separate taskbar visual inspection remains pending. |
| Empty and error states | Models, backups, official-mode diagnostics and invalid-registry states have clearer guidance. Diagnostic lists follow the selected provider and model rather than carrying over the previous result. |
| Loading and keys | Diagnostics and safe launch display operation status. F1 opens the guide, Alt+1–6 changes pages and Esc cancels an active operation. Navigation handlers were exercised. Full manual tab-order and assistive-technology checks remain pending. |

Screenshots come from a synthetic profile. DPI layout images are marked by the simulated scale.

[Light](screenshots/dashboard-light.png) · [Dark](screenshots/dashboard-dark.png) · [Providers](screenshots/providers-light.png) · [100% layout](screenshots/dpi-100-layout.png) · [125% layout](screenshots/dpi-125-layout.png) · [150% layout](screenshots/dpi-150-layout.png) · [200% layout](screenshots/dpi-200-layout.png)

## Real-world acceptance

| Check | Result |
| --- | --- |
| DeepSeek Flash and DeepSeek V4 Pro | **Blocked / Not Tested**. The direct and default-route DNS checks could not resolve the official endpoint in the execution environment. User approval covered up to four model requests. Zero model requests were sent, and the existing key was not decrypted for the run. |
| Responses, streaming, function calls and multi-turn tool output | Mock Responses, SSE and function calling checks passed. The bounded live multi-turn harness compiled without reading credentials or making requests. Live model checks remain pending. |
| Flash → Pro → official, preserving sign-in and unrelated settings | Passed against a temporary fixture, with a separate read-only check of the current installed configuration's MCP spans. Real desktop acceptance remains pending. |
| ChatGPT shutdown and Safe Launch | Process-state, quiet-period and deadline tests passed. Actual desktop shutdown and restart were left for separately approved acceptance. |
| Other providers | Not Tested with live credentials. See the [provider matrix](COMPATIBILITY.md) and [user acceptance checklist](ACCEPTANCE.md). |

## Release readiness

- [x] Independent local Git repository and preserved previous versions.
- [x] Portable EXE, Windows ZIP, clean source archive and SHA-256 values.
- [x] Local source, binaries, archives and candidate history scanned for common sensitive patterns.
- [x] Dependencies and icon provenance documented. MIT notice included for the candidate.
- [x] Local Windows Antivirus custom scan and Authenticode status recorded in the release verification record.
- [ ] Verified live providers and actual desktop restart.
- [ ] Native DPI checks on the remaining system scales and separate-machine installation.
- [ ] Representative downloaded SmartScreen test and hosted GitHub Actions run.
- [ ] Explicit permission before any GitHub push or publication.

See [security audit](SECURITY-AUDIT.md) and [draft GitHub release notes](RELEASE-NOTES.md).
