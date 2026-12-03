# RC security and reliability audit

Scope is the local desktop manager, its credential-helper path, diagnostics, provider templates and packaged artifacts. Live upstream provider behavior and the effective settings inside the ChatGPT process are separate acceptance checks.

| Control | Verification |
| --- | --- |
| DPAPI protection and plaintext boundaries | Current-user protection and endpoint-specific entropy stayed in place. Synthetic credential round trip, old DeepSeek migration, helper stdout and encrypted backup bytes passed. The helper's stdout is the documented local credential channel. No raw provider response body or token is printed by diagnostics. |
| Endpoint changes and isolation | Endpoint changes with a saved key require confirmation. The old key stays bound. Handles HTTPS and HTTP loopback. Rejects URL user information, query strings, fragments, encoded paths and ambiguous display characters. Redirects are disabled in manager diagnostics. |
| Credential helper | Validates active provider, protocol and exact base URL. The saved provider block must match the DPAPI-protected hash. An altered base URL was tested with matching altered arguments and rejected. |
| Environment | `CODEX_HOME` and the earlier data-root override remain supported. Tests use independent folders. A current installed configuration copy was read without writing the live file. No secrets from environment variables are accepted as custom headers. |
| Atomic and concurrent writes | Write a same-directory temporary file, flush, compare the expected revision and replace. Tested a stale source revision, an injected interruption, restoration and separate provider-registry conflict handling. A concurrent independent writer can still race after the final hash check. |
| Backups and rollback | DPAPI protects exact original bytes. Restoration rejects backups containing a legacy inline bearer token. Syntax, external edits and a failed restore leave the current fixture intact. |
| TOML, MCP and official authentication | Preserves unaffected statements. The generated fixture was parsed independently, and installed configuration MCP spans were compared in a read-only test. Isolated official sign-in file remained byte-identical. |
| Template trust | Rejects unsupported or malformed field structures and misleading direction controls. Import discards local-only values and starts with a fresh reference. Export omits credential references, header values and custom URLs. |
| Release scan | Scanned the candidate files, archive members, executable encodings and reachable local Git history for credential patterns and local identifiers. This is a pattern scan, with no finding in the scanned artifacts. |

### Remaining boundaries

- Windows DPAPI does not isolate secrets from malicious software already running as the same Windows user.
- The manager verifies its user-level config before handing a token to Codex. The receiving client controls its network transport and higher-priority config layers. Use trusted projects, administrators and endpoint operators.
- The manager treats unsupported or externally edited protected layouts as recovery cases. Backup records are account-bound.
- The unsigned candidate can produce an unknown-publisher or reputation warning when downloaded. The locally built file had no downloaded-file marker. No SmartScreen bypass, exception or policy change was used. [Microsoft SmartScreen reputation guidance](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)
- A scoped Defender scan checks only the scanned artifacts under the local signature database. Record its result as a point-in-time test, separate from reputation.
