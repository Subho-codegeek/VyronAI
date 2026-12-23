# Architecture

## Overview

```mermaid
flowchart LR
    UI[Vyron.Desktop<br/>WinUI 3 · MVVM] --> Core
    UI --> AI
    UI --> Opt[Vyron.Optimizer]
    Core[Vyron.Core<br/>models · interfaces · rules · analysis] 
    SM[Vyron.SystemMonitor<br/>NT APIs · WMI · registry · SCM] --> Core
    Sec[Vyron.Security<br/>signatures · safety policy · guard] --> Core
    AI[Vyron.AI<br/>model manager · llama.cpp · prompts] --> Core
    Opt --> Core
    Opt --> Sec
    Infra[Vyron.Infrastructure<br/>SQLite/EF Core · logging · paths] --> Core
```

`Vyron.Core` has no Windows-specific code and depends on nothing else. Every other module implements Core interfaces (`Abstractions/`). The Desktop project composes everything with `Microsoft.Extensions.DependencyInjection` (`App.xaml.cs`).

| Project | Target | Responsibility |
|---------|--------|----------------|
| Vyron.Core | net10.0 | Domain models, interfaces, curated `KnowledgeBase`, `RuleBasedClassifier`, `AnalysisService` (scan → safety → rules → AI → validation), `SystemStateStore` |
| Vyron.SystemMonitor | net10.0-windows | `ProcessScanner` (`NtQuerySystemInformation`, two-sample CPU/I/O, ancestry with PID-reuse guard, windows/UWP/audio attribution), `SystemMetricsProvider`, `SystemInfoProvider` (WMI), `StartupScanner`, `ServiceScanner` (read-only SCM), `MonitoringService` |
| Vyron.Security | net10.0-windows | `SignatureVerifier` (offline WinVerifyTrust, embedded + catalog), `ProtectedProcessRegistry`, `SafetyPolicy`, `RecommendationValidator`, `TerminationGuard`, `PathValidator` |
| Vyron.AI | net10.0-windows | `ModelCatalog` (manifest), `ModelDownloader` (HTTPS, trusted hosts, resume), `ModelManager` (verify/health/activate), `LlamaInferenceEngine` (LLamaSharp), `AiProcessAnalyzer`, `AssistantService`, prompts + GBNF grammars, strict `AiResponseParser` |
| Vyron.Optimizer | net10.0-windows | `ProcessTerminator` (identity-verified, graceful then forced), `OptimizationService` (before/after report), `StartupManager` (reversible), `AutomationService` |
| Vyron.Infrastructure | net10.0 | `VyronDbContext` + migrations, repositories, `DatabaseInitializer` (integrity check and recovery), `FileLoggerProvider` (JSON lines, rotation, retention), `AppPaths` |
| Vyron.Desktop | net10.0-windows10.0.26100 | Views, ViewModels (CommunityToolkit.Mvvm), navigation, dialogs, onboarding, single instance, theme |
| Vyron.Tests | net10.0-windows | xUnit v3 unit, integration and security tests |

## Analysis pipeline

1. **Scan**: one `NtQuerySystemInformation` snapshot plus a second sample after a short interval gives CPU and I/O rates. The scan adds image path, command line, signature (cached by path, size and modification time), windows, audio sessions, services, session and ancestry.
2. **Safety policy**: multi-signal protection (critical names inside `%WINDIR%`, kernel and session processes, services, security vendors by signer, Defender paths, own process, active app and its children, audio, user rules, cloud sync with active I/O). A critical name outside `%WINDIR%` or with a bad signature is flagged as **suspicious**.
3. **Rules**: `RuleBasedClassifier` uses the curated knowledge base. A curated entry counts only when the signer matches the expected publisher. Unknown processes are never "safe".
4. **AI (optional)**: one representative per executable goes to the local model in batches of 4. Unknown-purpose processes go first.
5. **Validation**: `RecommendationValidator` merges the AI result. The AI can only *raise* caution, or promote a process to "safe to review" with identity evidence (verified signature and curated publisher), no active work, confidence ≥ 0.75 and low risk.
6. **Action**: `TerminationGuard` re-checks a fresh scan right before any action. `ProcessTerminator` opens the process with minimal rights, verifies its identity (start time and path) on the same handle, sends `WM_CLOSE`, and uses `TerminateProcess` only as a fallback.

## AI integration

- **Runtime**: LLamaSharp 0.30 (llama.cpp) in process, with CPU and Vulkan backends. CUDA is disabled to keep the package small. The model loads lazily on first use and unloads after a configurable idle time (default 5 minutes). Before loading, the engine checks free memory, the GGUF magic bytes, and that file size and modification time match the verified install.
- **Models** (`config/models.manifest.json`, pinned Hugging Face revisions, SHA-256):
  - Qwen3 1.7B Q4_K_M (recommended, 1.28 GB)
  - Qwen3 0.6B Q8_0 (low-memory, 0.64 GB; Q8_0 because 4-bit quantization degrades tiny models)
  - Qwen3 1.7B Q8_0 (higher quality, 1.83 GB)
- **Prompting**: ChatML is built manually with an empty `<think></think>` block, which turns off Qwen3 thinking mode for latency. Process fields are sanitized (control tokens broken up) and labelled as data. Each process also gets a `state` in words ("idle, no window", "using 40% CPU"), because small models misread raw numbers. The reason is asked for in the form "what it is doing now; what closing it would affect".
- **Constrained output**: a GBNF grammar pins `id`, `process_name` and resource values to the input, and couples classification with the allowed actions. The reason cannot contain backslashes, so file paths cannot be copied into it. The parser then validates the schema strictly. If validation fails, the app falls back to rules for that process.
- **Explanation checks**: reasons that only repeat the category definitions or the input (name, publisher, purpose, path) are replaced with a neutral note, and text cut off by the length limit is trimmed to the last sentence or word. `Evaluation/AiQualityEvaluation.cs` measures these on 31 realistic processes after every prompt or model change.
- **Assistant**: streams tokens, builds context from live metrics and the latest scan, filters `<think>` blocks, and uses a deterministic answer when no model is installed.
- **Model lifecycle**: download (HTTPS only, trusted hosts only, HTTP Range resume, retry with backoff, idle timeout) → SHA-256 → atomic move → llama.cpp health check (grammar-constrained JSON) → Ready. A hash mismatch marks the model Corrupt and deletes the file.

## Persistence

SQLite at `%LOCALAPPDATA%\Vyron\vyron.db` through EF Core migrations. Tables: settings (JSON), application rules, installed models, optimization reports and actions, startup changes, scans and metric snapshots. Retention is configurable. If the database is corrupt, it is moved aside and a new one is created.

## UI

WinUI 3 with Mica, a custom title bar, and a `NavigationView` (adaptive pane) with 9 destinations plus an emergency-stop footer item. All page logic lives in ViewModels with `[ObservableProperty]` and `[RelayCommand]`. Services marshal to the UI thread through `UiDispatcher`. The app is unpackaged and self-contained (Windows App SDK bundled), runs `asInvoker`, and is per-monitor DPI aware.

**Notification area.** `TrayIconService` wraps `Shell_NotifyIcon` with a hidden Win32 owner window (WinUI 3 has no tray API) and re-adds the icon when Explorer restarts. `BackgroundModeService` hides the window instead of exiting when *Keep running in the notification area* is on, shows a one-time hint and automation results as notifications, and exits for real from the icon's menu. Restarts (language change, elevation) release the single-instance key first so the new process becomes the main instance.

**Localization.** Strings live in `Strings/<language>/Resources.resw` (en-US, hi, es, de, fr, pt-BR, ja, zh-Hans). XAML uses `x:Uid` (the English text stays inline as a design-time fallback); code uses `Loc.Get`/`Loc.Format`/`Loc.Plural` over MRT Core's `ResourceLoader`, and `{local:Localized Key=...}` covers style setters. The language choice is stored in `%LOCALAPPDATA%\Vyron\language` and applied in `Program.Main`, before any XAML loads, through `Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride` and the .NET culture. The installer writes that file on first install from the installer's language. The AI Assistant prompt asks Qwen3 to reply in the UI language; process classification stays in English because its output is schema-validated.

**Architectures.** x64 and ARM64 are published separately (`win-x64`, `win-arm64`); llama.cpp ships CPU backends for both and Vulkan for x64.
