# Codex Model Switcher

A portable Windows utility for switching Codex between its built-in OpenAI configuration and editable Responses providers. Preview changes, store endpoint-scoped credentials with Windows DPAPI, and restore the previous official configuration.

This independent third-party project has no affiliation with OpenAI, DeepSeek, Moonshot AI, Alibaba Cloud, Z.AI, MiniMax, OpenRouter, Ollama, or LM Studio.

![Codex Model Switcher dashboard](docs/screenshots/dashboard-light.png)

## Download

Pick the Windows ZIP from [Releases](https://github.com/GuanyuHe819/codex-model-switcher/releases) when available. The release candidate is unsigned. Download its checksum manifest and compare the listed SHA-256 with the Windows ZIP and extracted executable before opening them. A matching checksum checks file integrity, not publisher identity.

Use your own account and API key from the selected provider. Third-party API requests can incur separate charges. An endpoint described as OpenAI-compatible does not necessarily implement Codex's Responses API requirements.

## Manual validation

The maintainer reports successfully switching Codex to DeepSeek in a local Windows setup on December 28, 2026. This is a manual check on one setup, not a compatibility guarantee for every DeepSeek model, endpoint, or Windows installation. The executable remains unsigned and the version remains a release candidate.

## Quick start

1. Extract the portable archive and open **CodexModelSwitcher.exe**. Windows 11 includes the .NET Framework runtime. No installer or elevation is required.
2. Open **Providers**. Choose a preset or add a provider and models. For Qwen, copy the workspace-specific base URL from Model Studio. For Ollama or LM Studio, start your local server and use an installed model ID.
3. Use **Save API Key** if the provider needs one. Select the model on **Dashboard**, then preview and save the configuration.
4. Exit ChatGPT from its system tray menu and select **Safe Launch**. **Save & Restart** combines those steps and prompts before it starts waiting for you to exit.
5. Use **Restore Official** for the settings captured before switching. **Backup & Restore** provides complete configuration recovery and undo for the latest change in this session.

The program respects `CODEX_HOME` and defaults to `%USERPROFILE%\.codex`. Check **Settings** to confirm the file being edited. An older switcher can coexist, but use one editor at a time. For an isolated acceptance run, open a new PowerShell session:

~~~powershell
$env:CODEX_HOME = Join-Path $env:TEMP "codex-provider-manager-acceptance"
$env:CODEX_SWITCHER_DATA_DIR = Join-Path $env:TEMP "codex-provider-manager-data"
.\CodexModelSwitcher.exe
~~~

A separate ChatGPT desktop process may use a different environment. Use this isolated run to test editing, backups and diagnostics. Use your normal configuration for a desktop integration test after reviewing the preview.

## Provider templates

Documented routes checked 2026-12-03. Account, region and local model availability vary. See the manual validation note above for the reported DeepSeek switch. Other presets are not independently certified.

| Template | Protocol | Base URL or setup | Example model |
| --- | --- | --- | --- |
| [OpenAI Official / ChatGPT](https://learn.chatgpt.com/docs/auth) | Built-in | Existing ChatGPT sign-in | Existing saved selection |
| [OpenAI API](https://developers.openai.com/api/docs/models/gpt-5-mini) | Responses | `https://api.openai.com/v1` | `gpt-5-mini` |
| [DeepSeek](https://api-docs.deepseek.com/quick_start/agent_integrations/codex/) | Responses | `https://api.deepseek.com` | `deepseek-flash`, `deepseek-v4-pro` |
| [Kimi / Moonshot AI](https://platform.kimi.ai/docs/api/responses) | Responses | `https://api.moonshot.ai/v1` | `kimi-k3.1-pro`, `kimi-k3` |
| [Qwen / Model Studio](https://www.alibabacloud.com/help/en/model-studio/compatibility-with-openai-responses-api) | Responses | Region-specific workspace URL | `qwen4-max` |
| [GLM / Z.AI](https://docs.z.ai/api-reference/llm/chat-completion) | Chat Completions | `https://api.z.ai/api/paas/v4` | `glm-5.4` |
| [MiniMax](https://platform.minimax.io/docs/api-reference/responses-create) | Responses | `https://api.minimax.io/v1` | `MiniMax-M3.1-Flash`, `MiniMax-M3` |
| [OpenRouter](https://openrouter.ai/docs/api/api-reference/responses/create-responses) | Responses | `https://openrouter.ai/api/v1` | `openai/gpt-5-mini` |
| [Ollama](https://docs.ollama.com/api/openai-compatibility) | Responses subset | `http://localhost:11434/v1` | `qwen3:8b` |
| [LM Studio](https://lmstudio.ai/docs/developer/openai-compat/responses) | Responses subset | `http://localhost:1234/v1` | `openai/gpt-oss-20b` |
| Local AI / Custom | User-selected | Enter the server's documented base URL | Enter or discover a model |

The GLM template can probe connection and discovery. A Chat Completions-only endpoint needs a gateway that exposes Responses for Direct Mode. This build has a probe interface for future adapters.

## Diagnostics and model state

Results are **Passed**, **Failed**, **Unsupported**, or **Not Tested**. Each run uses synthetic inputs, makes at most four model calls and may incur charges. Optionally, include a generated color square to probe vision. A Responses pass validates the tested response shape. Streaming, function calling and vision are checked independently. A failed test can reflect account permissions, a provider-specific request requirement or the small token budget.

The dashboard shows your selection and saved TOML separately. The running model remains **Unknown** or **Restart Required**. Project and administrator settings can take precedence over user-level settings.

## Compatibility and troubleshooting

The [compatibility matrix](docs/COMPATIBILITY.md) separates documented protocols from live validation. The [acceptance checklist](docs/ACCEPTANCE.md) covers DeepSeek, local providers and desktop restart and recovery checks.

- **The API test reports a network error.** Check the endpoint in your provider's official documentation and confirm Windows can resolve its hostname. A DNS failure does not identify an invalid API key.
- **Codex stays on the previous provider.** Confirm `CODEX_HOME` in Settings, verify the saved configuration, then exit ChatGPT using its tray menu before selecting Safe Launch. Check whether project or administrator settings override the user configuration.
- **Recovery reports an external edit.** Review the managed settings first. Use Backup & Restore to recover an eligible encrypted snapshot if you need to replace the complete TOML.
- **Windows identifies an unknown publisher.** This release candidate is unsigned. Its detection and reputation behavior depend on how the file was acquired and on local Windows policies. Use the published checksum and normal Windows security policy to decide whether to run it.

Launch uses Windows system DPI. Cross-monitor DPI changes, independent clean-machine installation, desktop restart and recovery, and live behavior across provider models are separate checks. Chat Completions-only providers require a Responses gateway.

## Build and verify

Run on Windows with .NET Framework 4.8 or 4.8.1 and PowerShell.

~~~powershell
.\build.ps1 -Test
Get-FileHash .\dist\CodexModelSwitcher.exe -Algorithm SHA256
~~~

The build uses the Windows .NET Framework compiler and embeds the icon and templates. There are no NuGet dependencies. The Actions workflow builds and scans artifacts without publishing releases.

[Architecture](docs/ARCHITECTURE.md) · [Product quality review](docs/PRODUCT-QUALITY-REVIEW.md) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Release verification](docs/VERIFICATION.md)

## Interface

Screenshots use synthetic configuration.

![Provider registry](docs/screenshots/providers-light.png)

![Dark dashboard](docs/screenshots/dashboard-dark.png)

## Project information

[Roadmap](ROADMAP.md) | [Contributing](CONTRIBUTING.md) | [MIT license](LICENSE)
