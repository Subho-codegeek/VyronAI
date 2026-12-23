# Security

## Principles

1. **Deterministic rules decide; AI advises.** Safety policy, validator and termination guard are plain code with tests. Model output is untrusted input.
2. **Least privilege.** The app runs `asInvoker` and never asks for elevation. Processes are opened with `PROCESS_TERMINATE | PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE` only.
3. **No destructive system changes.** Services and scheduled tasks are read-only. The app does not edit the registry beyond `StartupApproved` values (the same mechanism Task Manager uses), and every change is recorded and restorable.
4. **Offline by default.** The only network access is model download from allow-listed hosts (`huggingface.co`) over HTTPS, with pinned revisions and SHA-256 verification, and the manual update check. The update check only reads the latest version number from GitHub's API and opens the fixed GitHub Releases page; it never downloads or runs an installer itself.

## Protection model

The following are always protected, whatever the AI says: Windows critical processes inside `%WINDIR%`, kernel and session infrastructure, services, processes outside the user's session, Windows components, Microsoft Defender, security, antivirus and VPN vendors (by verified signer), Vyron itself, the foreground and any windowed app with its child processes, processes playing audio, cloud sync with active I/O, and anything covered by a user "always protect" rule.

**Suspicious** processes are flagged for investigation and never ended automatically. These include critical Windows names running outside `%WINDIR%`, curated names with a wrong or invalid signer, and unsigned binaries in temp folders.

## Termination safeguards

- A fresh scan and `TerminationGuard` re-check run immediately before acting.
- Identity is verified on the same handle (PID, creation time, image path), which defends against PID reuse.
- Graceful `WM_CLOSE` first. `TerminateProcess` is a fallback, followed by a verified wait.
- Explicit user confirmation is required (Manual and Assisted modes).
- Automatic mode is off by default and requires opt-in confirmation. It also requires a curated entry that allows automation, a verified signature, minimum idle time and a per-run limit, and it honors the emergency stop.

## AI threat model

| Threat | Mitigation |
|--------|-----------|
| Prompt injection via process names or command lines | Fields are sanitized (`<|`, `|>`, think tags broken up) and labelled as data. Grammar-constrained output. The validator ignores AI attempts to touch protected processes. |
| Hallucinated identity or resources | Grammar pins id, name and resource values. The parser rejects mismatches. |
| Tampered or substituted model | SHA-256 at install, size and modification time check before every load, GGUF magic check, health check. |
| Malicious download source | HTTPS only, host allow-list, pinned revisions, size limits. |

## Tests

`tests/Vyron.Tests/Security` covers guard decisions, real termination of a self-started `ping.exe`, PID-reuse and path-mismatch rejection, minimal access rights, a scan for forbidden P/Invoke (for example `NtSetInformationProcess` and debugging APIs), no P/Invoke in the AI assembly, the `asInvoker` manifest, and path validation.

## Reporting

Report vulnerabilities privately to the maintainers through GitHub: [Report a vulnerability](https://github.com/Subho-codegeek/VyronAI/security/advisories/new). Do not open a public issue.
