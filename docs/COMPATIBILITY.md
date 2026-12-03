# Provider compatibility matrix

Provider documentation was checked on 2026-12-03. **Verified** requires a recorded live result for the specified model and client path. **Documented but untested** indicates an official API contract with local live checks still pending. **Limited compatibility** indicates a documented subset or model-dependent function. **Gateway required** indicates that the listed template uses Chat Completions and needs a Responses endpoint to apply.

| Provider | Status | RC live result and scope | Official reference |
| --- | --- | --- | --- |
| OpenAI Official / ChatGPT | Documented but untested | Isolated config restore and auth-file preservation pass. RC desktop sign-in and inference pending. | [Codex authentication](https://learn.chatgpt.com/docs/auth) |
| OpenAI API | Documented but untested | Not Tested, no authorized key. | [GPT-5 mini](https://developers.openai.com/api/docs/models/gpt-5-mini) |
| DeepSeek Flash | Documented but untested | Not Tested. Official endpoint hostname did not resolve in the execution environment. | [DeepSeek Responses](https://api-docs.deepseek.com/guides/responses_api/) |
| DeepSeek V4 Pro | Documented but untested | Not Tested for the same connectivity reason. | [DeepSeek Responses](https://api-docs.deepseek.com/guides/responses_api/) |
| Kimi / Moonshot AI | Documented but untested | Not Tested, no authorized key. | [Kimi Responses](https://platform.kimi.ai/docs/api/responses) |
| Qwen / Model Studio | Documented but untested | Not Tested, requires a regional workspace URL and authorized key. | [Model Studio Responses](https://www.alibabacloud.com/help/en/model-studio/compatibility-with-openai-responses-api) |
| GLM / Z.AI | Gateway required | Not Tested. Direct Mode is unavailable for this Chat Completions template. | [Z.AI Chat Completion](https://docs.z.ai/api-reference/llm/chat-completion) |
| MiniMax | Documented but untested | Not Tested, no authorized key. | [MiniMax Responses](https://platform.minimax.io/docs/api-reference/responses-create) |
| OpenRouter | Documented but untested | Not Tested, no authorized key. Availability depends on the model and selected routing provider. | [OpenRouter Responses](https://openrouter.ai/docs/api/api-reference/responses/create-responses) |
| Ollama | Limited compatibility | Not Tested against a local server. Documented Responses features depend on the installed Ollama version and model. | [Ollama OpenAI compatibility](https://docs.ollama.com/api/openai-compatibility) |
| LM Studio | Limited compatibility | Not Tested against a local server. Documented Responses behavior depends on the server version and model. | [LM Studio Responses](https://lmstudio.ai/docs/developer/openai-compat/responses) |
| Custom / local | Limited compatibility | User-configured endpoint. Test Responses and the selected model independently. | [Codex advanced configuration](https://learn.chatgpt.com/docs/config-file/config-advanced) |

There are no Verified live rows in this candidate. Synthetic HTTP acceptance, local TOML writes and migration tests are tracked separately.
