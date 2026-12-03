# Changelog

## 1.0.0-rc.1 — 2026-12-03

- Aligns the dashboard selections and adds a concise quick-start guide, keyboard navigation and activity feedback.
- Improves diagnostic result scoping and empty-state guidance.
- Rejects unsafe template fields, validates the protected provider block before key release, and guards registry writes against external edits.
- Protects recovery from reintroducing a legacy inline bearer token.
- Adds a scoped DeepSeek live acceptance harness with explicit confirmation and a four-request ceiling, and publishes an acceptance matrix with pending checks.

## 1.0.0-local.1 — 2026-12-03

- Introduces the editable provider registry, model profiles, templates and Direct Responses mode.
- Adds connection tests with discovery, Responses/SSE, tool calls and optional vision.
- Adds endpoint-bound DPAPI credentials, legacy DeepSeek migration, preview, encrypted backup history and official restore.
- Adds English navigation, light/dark themes, a Windows build workflow and isolated acceptance tests.
- Keeps the previous 2.1 utility in place. The Windows file version is 3.0.0.0 to distinguish the Universal Manager from that utility.
