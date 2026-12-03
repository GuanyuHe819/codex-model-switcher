# Release candidate acceptance checklist

## Safe local smoke test

- [ ] Verify the EXE and archive SHA-256 values, then open the candidate from a normal Windows account.
- [ ] Use an isolated `CODEX_HOME` first. Try a provider preview, add and remove a test provider, check backup history, then restore the official configuration.
- [ ] On Windows, launch at 100%, 125%, 150% and 200% system scaling. Check long labels, tab order, resizing and the taskbar icon. Test a second Windows installation if available.

## Optional billable DeepSeek acceptance

Use the Windows account that saved the key, on a network that can reach the official DeepSeek endpoint. The source archive includes a bounded acceptance runner:

~~~powershell
.\tools\Test-DeepSeekLive.ps1 -ApproveCharges
~~~

It uses the existing encrypted DeepSeek key, requests only `https://api.deepseek.com/responses`, refuses HTTP redirects, and makes at most four model calls. For each model, it checks a streamed Responses function call and returns a fixed synthetic function result in a second request. The console prints status categories and HTTP codes. The runner does not edit Codex's configuration or launch ChatGPT.

- [ ] Confirm that both models pass streaming, the expected function call and the follow-up.
- [ ] In the manager's Diagnostics page, select a provider and model, review the endpoint and explicitly approve possible API charges. For Kimi, Qwen, OpenRouter and other vendors, use their own authorized credentials. Leave the result **Not Tested** until the request runs.

## Desktop integration with separate approval

- [ ] Confirm there is no important running task. Obtain explicit approval to change the real config and relaunch the desktop app.
- [ ] Open the RC, confirm the actual `CODEX_HOME` path and verify ChatGPT's official sign-in before switching.
- [ ] Apply DeepSeek Flash and use **Safe Launch** after exiting ChatGPT from its tray menu. Start a new synthetic test conversation and verify the observed provider/model in the application's available model indicators.
- [ ] Repeat the controlled switch to DeepSeek V4 Pro. Review the saved config and verify actual inference separately.
- [ ] Select **Restore Official**, allow one more controlled relaunch and confirm the previous OpenAI model settings and official sign-in are usable. Check that MCP entries and unrelated settings were retained.
- [ ] Keep the encrypted backup until the round trip passes. If there is an external edit, review it before choosing a full-history rollback.

## Publishing

- [ ] Run GitHub Actions in the intended repository and scan all reachable history, including imported history if any.
- [ ] Run Defender on the exact final files and observe the downloaded build's normal SmartScreen behavior. Follow the organization's Windows security policy.
- [ ] Check local and live test results against the matrix, then obtain owner approval before publishing or pushing.
