# Architecture

The manager uses WinForms and the .NET Framework HTTP, cryptography and process APIs. It carries forward the original icon, standalone EXE workflow, DPAPI migration, atomic replacement pattern and quiet-period behavior.

| File | Responsibility |
| --- | --- |
| `provider-presets.json`, `src/ProviderRegistry.cs` | Built-in templates, editable registry, validation and sanitized export |
| `src/LocalData.cs` | Runtime paths, atomic files, DPAPI and endpoint-scoped credentials |
| `src/TomlDocument.cs` | Validate TOML statement spans and preserve unrelated text |
| `src/CodexConfiguration.cs` | Preview, protected restore record, managed TOML, conflict detection and backup history |
| `src/Diagnostics.cs` | Direct Responses requests, normalized results and a probe interface |
| `src/DesktopLaunch.cs` | Store, Windows App Paths and custom executable launch; identity checks and deadline |
| `src/MainWindow.cs`, `src/Editors.cs` | English navigation, editors, confirmation prompts and themes |
| `src/Program.cs`, `src/AcceptanceTests.cs` | Single-instance entry, credential helper and isolated tests |

## Applying a selection

1. Read UTF-8 TOML into statement spans. Select a provider and model. Generate a manager-owned table and a small root settings block.
2. Preserve the original official settings and managed-block hashes in a DPAPI-encrypted TOML comment. Keep unrelated statements and tables.
3. Show the proposed endpoint, model, protocol and settings. At commit, recheck the source hash, install the helper when necessary and protect the exact previous bytes as a backup.
4. Flush the staging file, verify the current hash again, and replace the config from the same directory. Validation and write errors leave the pre-change config in place or available from backup history.
5. Verify the managed block for **Restore Official** and restore the recorded settings while retaining unrelated changes. Use explicit backup restoration if an external tool rewrote the managed block.

The parser validates common and supported TOML structures. It does not emulate Codex's complete schema or all higher-priority TOML layers. Windows atomic replacement does not provide compare-and-swap against other applications editing the file at the exact instant of replacement.

## Credential and launch boundaries

The credential helper checks the managed provider ID, normalized endpoint and protocol before returning the scoped bearer token over the documented stdout channel. The official sign-in file is untouched. See [Security](../SECURITY.md).

Safe Launch waits on relevant process state and a short quiet period, with a 45-second deadline. It can use the packaged desktop activation identity, Windows App Paths or an executable you select. It does not terminate tasks or processes.
