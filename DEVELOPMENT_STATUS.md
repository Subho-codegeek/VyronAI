# Development Status

Version 1.0.0, with v1.0.1 changes on `main`. Last updated 2026-12-24.

## Build status

- `dotnet build Vyron.sln`: 0 warnings, 0 errors (Debug and Release). Solution and project builds share one output folder: `src/Vyron.Desktop/bin/<Configuration>/net10.0-windows10.0.26100.0/win-x64`.
- Self-contained Release publish for win-x64 and win-arm64. The publish script checks that `Vyron.exe`, `llama.dll` and `ggml-cpu.dll` are built for the target CPU.
- Inno Setup installers `Vyron-Setup-x64.exe` (56 MB) and `Vyron-Setup-arm64.exe` (54 MB) in eight languages, with `SHA256SUMS.txt`. File names carry no version so README links to the latest release stay stable. Optional Authenticode signing via `-Sign`. Validated on x64:
  - Clean install: silent install, Start Menu shortcut, launch, clean exit. The installer language (tested: Japanese) becomes the app language, and the publisher shows as Subhamay Paul.
  - Upgrade 1.0.0 → 1.0.1 while the app was running: the installer closed the app, one uninstall entry remained (version 1.0.1), and models, settings and history were kept (onboarding not shown again).
  - Uninstall: program, shortcuts and registration removed. User data kept in silent mode; interactive uninstall asks.

## Test results

181 / 181 passed (about 32 s), including real-model integration tests with Qwen3 1.7B Q4_K_M. The AI quality evaluation (below) runs on request.

GitHub Actions: **CI** builds, tests and checks translations on every push and pull request; **Release** builds and publishes both installers when a `v*` tag is pushed. Real-model tests skip in CI because no model is downloaded there.

| Suite | Coverage |
|-------|----------|
| Unit | Safety policy, rule classification, knowledge base, AI validator and parser (including prompt-echo detection), prompt sanitization and grammar, model catalog, downloader (resume, 416, hash mismatch, untrusted host), model manager (including offline/manual model install), sustained-load detection, formatting |
| Integration | Real process, startup and service scans, metrics, SQLite persistence and recovery, file logger rotation, real llama.cpp inference, health check, cancellation, tampered model, low-memory refusal with rule-based fallback |
| Security | Termination guard, real child-process termination, PID reuse, path mismatch, forbidden P/Invoke scan, access rights, `asInvoker` manifest, path validation |

Additional validation:

- **AI quality evaluation** (`Evaluation/AiQualityEvaluation.cs`, 31 realistic processes, Qwen3 1.7B Q4_K_M on Vulkan, about 50 s):

  | Metric | v1.0 prompt | v1.0.1 prompt |
  |--------|-------------|---------------|
  | Valid answers | 100% | 100% |
  | Agreement with expected category | 90% | 90% |
  | Unsafe answers ("safe" for something that isn't) | 0 | 0 |
  | Reasons that only repeat the input | 42% | 3% |
  | Reasons that explain the effect of closing | 0% | 65% |
  | Reasons cut off mid-word | possible (180-character cap) | 0 (sentence-safe trimming) |

  The three disagreements are all more cautious than expected (OneDrive, WebView2 and a Realtek service called "protected" instead of "requires attention"). Two prompt variants that did worse were rejected: example effects in the prompt (13% repeated, 26% explained) and the knowledge base's closing advice as input (copied verbatim, and facts leaked between processes in a batch).

- **Offline:** AI, system and persistence integration tests (20/20) and the running app's AI assistant all worked with every HTTP(S) request sent to an unreachable proxy.
- **GPU:** All real-model tests pass on Vulkan (`VYRON_TEST_GPU=1`) on an NVIDIA RTX 2000 Ada laptop GPU.
- **Accessibility:** `scripts/a11y-audit.ps1` (UI Automation) reports 0 interactive controls without an accessible name across all 9 pages.
- **Notification area:** with the setting on, closing the window hides Vyron and the icon appears in the notification area; launching Vyron again shows the same instance; with the setting off, closing exits.
- **Languages:** all 7 translations have the same 719 keys as English with matching placeholders (`scripts/check-translation.ps1`). German, Hindi and Japanese were checked on screen, including the in-app language switch and restart.

## Measured performance (dev PC: 20 logical CPUs, 32 GB, NVIDIA RTX 2000 Ada 4 GB, Windows build 26300)

| Metric | Result |
|--------|--------|
| Startup to window (Release, installed) | 1.3 s |
| Idle CPU (Release, dashboard open) | 0.08 % |
| Idle memory (Release, model unloaded) | 244 MB working set / 124 MB private |
| Full system scan (≈490 processes) | 2.9 s |
| Model load (1.7B Q4_K_M) | 1.0 s |
| AI inference throughput (CPU) | about 15.6 tokens/s |
| AI classification of 3 processes | 17.4 s on CPU, 5.0 s on GPU (Vulkan), 3/3 valid |
| Model download | 1.28 GB at about 10.6 MB/s, resume verified |

## Completed

- All modules and pages listed in the README.
- Onboarding with model download, resume, verify and health check. Offline model install from a manually copied file.
- Dashboard with peaks and averages, plus sustained CPU, memory and disk load alerts.
- Scan, processes, startup (reversible), services (read-only), assistant, history and model manager.
- Settings, including restore defaults and language selection.
- Three operating modes with emergency stop. Notification-area icon so automation keeps running when the window is closed.
- UI in 8 languages (en, hi, es, de, fr, pt-BR, ja, zh-Hans); the AI Assistant replies in the selected language.
- Per-user installers for x64 and ARM64 with upgrade support, signing hooks, and docs.
- GitHub repository with CI, tag-triggered releases, and a manual **Check for updates** in Settings (reads the latest GitHub release; never downloads or runs anything itself).
- v1.0.1: AI explanations that say what the process is doing and what closing it would affect, never contain file paths and never end mid-word; confidence shown as high, medium or low; **Report a wrong explanation** opens a pre-filled GitHub issue; AI quality evaluation; issue templates (bug, AI explanation, translation) and Discussions.

## In progress

None.

## Known limitations

- Per-process I/O rates include all I/O (disk, network, device), as NT reports them.
- Services and scheduled tasks are read-only by design. Scheduled tasks are shown but can only be toggled in Task Scheduler.
- Automatic mode runs only while Vyron is running (in the window or the notification area). There is no background service.
- Vulkan GPU acceleration is validated on NVIDIA only; AMD and Intel GPUs are untested. Changing the inference device takes effect after a restart. ARM64 uses CPU inference only.
- The ARM64 build is compiled and architecture-checked but has not been run on ARM64 hardware.
- Translations are machine-assisted and need review by native speakers. Explanations produced by the safety engine (reasons, warnings, service advice), knowledge-base descriptions and the AI's process analysis remain in English.
- The Hindi installer translation is an older community file; a few installer messages fall back to English.
- Without elevation, some protected or system processes cannot be inspected (shown as access restricted), and HKLM startup entries cannot be changed.
- The small models sometimes give generic reasons (for example "Idle, no window; closing it will not affect system functionality" for every idle helper). Reasons that only restate the category definitions or the input are replaced with a neutral note.
- The installers are not code-signed yet, so SmartScreen warns on first run.
- Inno Setup's license requests that commercial users buy a license.

## Remaining work

- Code-sign releases (needs a certificate; the scripts are ready).
- Run the ARM64 build on Windows on ARM hardware.
- Native-speaker review of translations; localize safety-engine explanations.
- Validate GPU on AMD and Intel hardware. Optionally add a CUDA backend download.
- Test with a screen reader (automated name audit passes).
