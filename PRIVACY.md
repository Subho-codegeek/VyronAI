# Privacy

Vyron processes everything on your device.

- **No telemetry, no analytics, no accounts.** The app makes no network calls except two that you start yourself: downloading AI models (onboarding or AI Model Manager) from `huggingface.co`, and **Settings → About → Check for updates**, which reads the latest release version from `api.github.com`. Neither request includes anything about your PC.
- **AI runs locally.** Process names, paths, command lines and metrics are passed to the in-process llama.cpp model only. They are never sent anywhere.
- **Reporting a wrong AI explanation is up to you.** **Processes → Report a wrong explanation** opens a GitHub issue form in your browser, pre-filled with that one process's name, publisher, description, path (with your user profile folder replaced by `%USERPROFILE%`), resource use and the AI's answer. Vyron itself sends nothing: you can edit or delete any of it, and nothing is shared unless you submit the issue.
- **What is stored** (in `%LOCALAPPDATA%\Vyron`):
  - `vyron.db`: settings, your application rules, installed-model records, optimization reports (process names, paths, before/after metrics), startup changes, scan summaries, periodic metric snapshots.
  - `logs\`: diagnostic logs (JSON lines), rotated daily and deleted after the configured retention.
  - `models\`: downloaded GGUF model files.
- **Controls** (Settings → Privacy): store scan history on or off, store performance snapshots on or off, history retention days, and log retention. Optimization History has **Clear history**. Startup changes that have not been restored are kept so you can still undo them.
- **Uninstall** asks whether to delete all of this data.
