# Security

- No telemetry or automatic network requests. Diagnostics require confirmation, identify the chosen endpoint, send synthetic inputs and block HTTP redirects.
- Keys are protected by current-user DPAPI with distinct entropy for each provider reference and full normalized endpoint. Endpoint changes with an existing key require confirmation. The new endpoint needs its own approved key.
- Keys are masked during entry. The program keeps them out of TOML, registry JSON, template exports and diagnostic results. Probe output contains normalized errors instead of response bodies or authorization headers.
- The executable supplies the key through Codex's local `auth.command` stdout contract. It verifies the saved provider ID, URL and protocol. The official ChatGPT credential store is untouched.
- Current-user DPAPI protects backup contents. Do not include local configuration, Windows-user state, keys or original backup directories in a release.
- Template export removes credential references, header values and custom URLs. Identification headers use a non-credential allowlist.
- Template import validates its field structure and creates a fresh credential scope. Local headers, help links and legacy options in imported files are discarded.
- The credential helper checks the integrity of the manager-owned provider block before it can return a key. Direct changes to that block require a fresh save or recovery. Complete backup restoration rejects an inline bearer token.

DPAPI is a protection boundary between Windows users. Another program already running as the same Windows user is outside this protection model. After receiving a credential, Codex controls its own HTTP transport and effective configuration layers. Use trusted project settings and the provider's confirmed HTTPS endpoint. Loopback HTTP is supported for local servers.

## Reporting

During private testing, report issues directly to the maintainer. On publication, use the repository's private vulnerability reporting if enabled. Include a version and synthetic reproduction. Remove keys, tokens, personal configuration and account identifiers.
