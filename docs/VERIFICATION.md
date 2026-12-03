# Release verification record

**Candidate:** 1.0.0-rc.1  
**Windows file version:** 3.0.0.1  
**Verification date:** 2026-12-03

| Item | Result |
| --- | --- |
| Local compiled executable | Native WinForms startup and isolated test suite, including read-only TOML fixture checking, passed. |
| UI rendering | Native Windows 144 DPI in light and dark themes. Simulated 96, 120, 144 and 192 DPI layouts, window shrinking and keyboard shortcut checks passed. |
| Authenticode | `NotSigned`. Release does not include a signing certificate. |
| Defender | Scoped custom scan of the candidate EXE returned exit code 0 and reported no threats. |
| SmartScreen | Local build had no Mark of the Web. Download-time reputation and prompts were not exercised. |
| DeepSeek live harness | Compiled. Direct and default-route preflight failed DNS resolution. No live credential was read and zero API model requests were sent. |
| Hosted CI | Pending Verification. The workflow is present in the source archive. |

Use the SHA-256 sums distributed with the candidate to verify the exact EXE and archives. A compiled local copy may have a different hash because the Windows compiler does not guarantee bitwise reproducibility.

[Product quality review](PRODUCT-QUALITY-REVIEW.md) · [Security audit](SECURITY-AUDIT.md) · [User acceptance checklist](ACCEPTANCE.md)
