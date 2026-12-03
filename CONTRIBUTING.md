# Contributing

1. Build and run the isolated tests on Windows using `.\build.ps1 -Test`.
2. Preserve the current user configuration, encrypted credential format and keyboard access. Add targeted tests for behavior that changes.
3. Use synthetic provider definitions and responses when developing. A new provider template needs an official API documentation link, an example model ID and an accurate compatibility status.
4. Run `python tools/scan_release.py . --history .` before proposing a release. Check distribution rights for any new dependency or asset.
5. For an issue, include the version, Windows edition, expected behavior and short reproduction. Use synthetic or redacted files. Send security reports through the channel described in [SECURITY.md](SECURITY.md).

The hosted workflow builds and uploads review artifacts. Release publication is a maintainer decision.
