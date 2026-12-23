<p align="center">
  <img src="docs/images/banner.svg" alt="Vyron: make Windows faster with AI that stays on your PC" width="100%">
</p>

<h3 align="center">Your PC is slow. Vyron finds out why and fixes it safely.</h3>

<p align="center">
  Vyron scans everything running on your Windows PC, explains each app in plain language with an AI that runs <b>entirely on your device</b>,<br>
  and helps you close the background clutter you don't need. It never touches anything Windows needs.
</p>

<p align="center">
  <a href="https://github.com/Subho-codegeek/VyronAI/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/Subho-codegeek/VyronAI?style=flat-square&color=1E6FD9&label=release"></a>
  <a href="https://github.com/Subho-codegeek/VyronAI/releases/latest"><img alt="Downloads" src="https://img.shields.io/github/downloads/Subho-codegeek/VyronAI/total?style=flat-square&color=7B3FE4&label=downloads"></a>
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square">
  <img alt="x64 and ARM64" src="https://img.shields.io/badge/arch-x64%20%7C%20ARM64-555555?style=flat-square">
  <img alt="AI runs 100% on-device" src="https://img.shields.io/badge/AI-100%25%20on--device-22C55E?style=flat-square">
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-A855F7?style=flat-square"></a>
  <a href="https://github.com/Subho-codegeek/VyronAI/actions/workflows/ci.yml"><img alt="Build status" src="https://img.shields.io/github/actions/workflow/status/Subho-codegeek/VyronAI/ci.yml?branch=main&style=flat-square&label=build"></a>
</p>

<p align="center">
  <a href="https://github.com/Subho-codegeek/VyronAI/releases/latest/download/Vyron-Setup-x64.exe"><img alt="Download for Windows (x64)" src="https://img.shields.io/badge/Download-Windows%20x64-1E6FD9?style=for-the-badge"></a>
  &nbsp;
  <a href="https://github.com/Subho-codegeek/VyronAI/releases/latest/download/Vyron-Setup-arm64.exe"><img alt="Download for Windows on ARM" src="https://img.shields.io/badge/Download-Windows%20on%20ARM-7B3FE4?style=for-the-badge"></a>
</p>
<p align="center">
  <sub>Free and open source · about 56 MB · installs in seconds without admin rights · <a href="https://github.com/Subho-codegeek/VyronAI/releases/latest">all downloads and checksums</a></sub>
</p>

<p align="center">
  <img src="docs/images/dashboard.png" alt="Vyron dashboard with live CPU, memory and disk, an AI health analysis and quick actions" width="900">
</p>

---

## Why Vyron?

Task Manager tells you *what* is running. Vyron tells you **what it is, whether you need it, and whether it's safe to close**, then does it for you only after you confirm.

<table>
<tr>
<td width="50%" valign="top">

### 🧠 It understands your PC
Not just "high RAM". Vyron knows which of your hundreds of processes are Windows itself, your security software, the apps you're using, and which are idle helpers nobody needs. It explains each one in plain language.

</td>
<td width="50%" valign="top">

### 🛡️ It never breaks Windows
Hard safety rules decide what can be touched. The AI can explain and suggest, but it can **never** override protection of Windows, security software, services, or anything you're working in.

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 🔒 Your data never leaves your PC
The Qwen3 AI model runs on your own CPU or GPU through llama.cpp. No cloud, no account, no telemetry. After a one-time model download, Vyron works fully offline.

</td>
<td width="50%" valign="top">

### ⚡ Light on your PC
About 0.1% CPU when idle. The AI loads only when you use it and unloads itself afterwards. No background service and no bloat. A PC optimizer shouldn't slow your PC down.

</td>
</tr>
</table>

## How it works

```mermaid
flowchart LR
    A["🔍 Scan<br/>processes, startup apps,<br/>services"] --> B["🛡️ Safety engine<br/>protects Windows, security<br/>and apps you're using"]
    B --> C["🧠 Local AI<br/>explains every app<br/>in plain language"]
    C --> D["✅ You decide<br/>review and confirm"]
    D --> E["📈 Real results<br/>measured before/after<br/>report"]
```

No fake "boost scores" or invented numbers: every optimization comes with a **measured** before/after report of CPU, memory and disk.

## Everything inside

| | |
|---|---|
| 📊 **Live dashboard** | CPU, memory (including reclaimable cache), disk and processes in real time, with 5-minute charts, peaks and sustained-load alerts. |
| 🔍 **One-click System Scan** | Sorts every process into **Safe to review**, **Requires attention** or **Protected**, and finds heavy startup apps and services. |
| 📋 **Smart process list** | Search, sort and filter, with publisher, digital signature, parent app and an AI explanation for each process. End selected apps in one click, with confirmation. |
| 🚀 **Startup apps** | See what launches when you sign in and switch entries off exactly like Task Manager does. Every change can be undone. |
| ⚙️ **Services, explained** | A read-only view of Windows services with plain-language guidance. Vyron never stops or reconfigures services. |
| 💬 **AI Assistant** | Ask *"Why is my RAM so high?"* or *"Is OneDrive safe to close?"* and get answers based on live data from your PC, in your language. |
| 🤖 **AI Model Manager** | Download, verify (SHA-256), switch and remove local models. Pick Qwen3 1.7B for quality or 0.6B for older PCs. |
| 🌙 **Manual, Assisted or Automatic** | You choose how hands-on you are. Automatic mode is off by default, closes only verified idle helpers you allow, keeps running in the notification area, and has an emergency stop. |
| 📈 **Optimization history** | Every action, every result, every restorable change, with real measurements. |

## See it in action

<table>
<tr>
<td width="50%"><img src="docs/images/processes.png" alt="Process list filtered to apps that are safe to review, with an AI explanation"></td>
<td width="50%"><img src="docs/images/assistant.png" alt="AI Assistant answering which background apps can be closed"></td>
</tr>
<tr>
<td align="center"><b>Every process explained</b><br><sub>Classification, risk, evidence and an on-device AI explanation</sub></td>
<td align="center"><b>Ask anything about your PC</b><br><sub>Answers come from live system data, not guesses</sub></td>
</tr>
<tr>
<td width="50%"><img src="docs/images/scan.png" alt="System Scan results: safe to review, requires attention and protected"></td>
<td width="50%"><img src="docs/images/hindi.png" alt="Vyron dashboard in Hindi"></td>
</tr>
<tr>
<td align="center"><b>A full checkup in about a minute</b><br><sub>Processes, startup apps and services, with or without AI</sub></td>
<td align="center"><b>Speaks your language</b><br><sub>Shown here in हिन्दी</sub></td>
</tr>
</table>

## Get started in 60 seconds

1. **Download** the installer: [Windows x64](https://github.com/Subho-codegeek/VyronAI/releases/latest/download/Vyron-Setup-x64.exe) for most PCs (Intel/AMD), or [Windows on ARM](https://github.com/Subho-codegeek/VyronAI/releases/latest/download/Vyron-Setup-arm64.exe) for Snapdragon PCs. Not sure? Open **Settings → System → About** and check *System type*.
2. **Run it.** It installs for your user only, without an admin prompt. If Windows shows *"Windows protected your PC"*, click **More info → Run anyway** ([why?](#why-does-windows-say-windows-protected-your-pc)).
3. **Pick an AI model** when Vyron opens (about 1.3 GB, downloaded once and verified), or skip it and use rule-based mode.
4. Click **Scan System**, review what Vyron found, and choose **Optimize Selected**.

## Vyron's safety promise

Vyron will **never**:

- ❌ close Windows system processes, security or antivirus software, or services
- ❌ close an app you're using, its helpers, anything playing audio, or a cloud sync in progress
- ❌ close unknown programs automatically
- ❌ delete files, "clean" the registry, or change Windows settings behind your back (startup changes are made only when you ask, and can be undone in one click)
- ❌ let the AI make the final call: it explains and suggests, the safety rules and **you** decide
- ❌ send your process list, files or usage data anywhere

Read the details in [SECURITY.md](SECURITY.md) and [PRIVACY.md](PRIVACY.md).

## Speaks your language

**English · हिन्दी · Español · Deutsch · Français · Português (Brasil) · 日本語 · 简体中文**

Vyron follows your Windows display language, or you can pick one in **Settings → Appearance**. The installer is translated too, and the AI Assistant replies in your language. Spotted an awkward translation? [Help improve it](CONTRIBUTING.md#translations).

## System requirements

| | |
|---|---|
| **Windows** | Windows 10 version 2004 (build 19041) or later, or Windows 11 |
| **Processor** | x64 (Intel/AMD) or ARM64 (Snapdragon) |
| **Memory** | 8 GB recommended for the default AI model; 4 GB works with the smaller model or without AI |
| **Disk** | about 260 MB for the app, plus 0.6–1.8 GB for the AI model you choose |
| **Permissions** | Standard user. No administrator rights needed |

## FAQ

<details>
<summary><b>Is Vyron really free?</b></summary>

Yes. Vyron is open source under the MIT license, with no ads, no account, no premium tier and no data collection.
</details>

<details>
<summary><b>Does it need the internet?</b></summary>

Only twice: to download the AI model once (from Hugging Face, verified with SHA-256), and when you click **Check for updates**. Everything else, including the AI, works offline.
</details>

<details>
<summary><b>Will it actually make my PC faster?</b></summary>

Vyron frees CPU and memory taken by idle background apps and unnecessary startup apps. How much you gain depends on your PC. Every action shows a **measured** before/after report, never a made-up score. It isn't a magic "booster" and it won't touch anything Windows needs.
</details>

<details>
<summary id="why-does-windows-say-windows-protected-your-pc"><b>Why does Windows say "Windows protected your PC"?</b></summary>

Windows SmartScreen warns about new apps that aren't code-signed or haven't been downloaded by many people yet. Vyron isn't code-signed yet (signing is on the roadmap). Click **More info → Run anyway**. To verify your download, compare `Get-FileHash .\Vyron-Setup-x64.exe` with `SHA256SUMS.txt` on the [release page](https://github.com/Subho-codegeek/VyronAI/releases/latest). The full source code is right here.
</details>

<details>
<summary><b>Does it work without the AI model?</b></summary>

Yes. The safety engine, scans, process list, startup manager and optimization all work without AI. The assistant then gives rule-based answers from your live data. The AI adds plain-language explanations and conversation.
</details>

<details>
<summary><b>Can it use my GPU?</b></summary>

Yes, on x64 PCs: choose **GPU when available** in **Settings → Local AI** (Vulkan on NVIDIA, AMD and Intel GPUs). On a laptop RTX GPU this made AI analysis about 3× faster. ARM64 PCs use the CPU.
</details>

<details>
<summary><b>How do I uninstall it?</b></summary>

**Settings → Apps → Installed apps → Vyron → Uninstall.** The uninstaller asks whether to also delete your AI models, history and settings.
</details>

## Advanced

<details>
<summary><b>AI models and offline installation</b></summary>

Models are listed in [config/models.manifest.json](config/models.manifest.json). Each entry has a pinned Hugging Face revision, exact size, SHA-256, quantization, minimum memory and license. Download a model from onboarding or from **AI Model Manager**. Downloads resume after interruptions, are verified with SHA-256, and get a llama.cpp health check before they are marked Ready.

You can also install a model offline. Download the file from the manifest URL on another machine, copy it to `%LOCALAPPDATA%\Vyron\models\<model-id>\<fileName>`, and click **Download** in AI Model Manager. Vyron detects the full-size file and verifies it (SHA-256 and health check) instead of downloading it.

To add a model, append a manifest entry with a pinned `resolve/<commit>` URL on a trusted host, the exact `sizeBytes`, and the `sha256` from the repository's file page. Bump `version` to offer an update for an existing model.
</details>

<details>
<summary><b>llama.cpp configuration</b></summary>

llama.cpp runs inside the app through LLamaSharp. No separate server or install is needed. The native CPU backends (x64: AVX/AVX2/AVX-512 auto-detected; ARM64) and the Vulkan backend (x64) ship in the app's `runtimes\<rid>\native` folder. These options are in **Settings → Local AI**:

| Setting | Default | Notes |
|---------|---------|-------|
| Inference device | CPU only | *GPU when available* uses Vulkan and falls back to CPU. Takes effect after restart. |
| GPU layers | 99 (all) | Lower this value if the GPU runs out of memory. |
| CPU threads | 0 (auto) | Auto uses half the logical processors, up to 8. |
| Unload after inactivity | 5 minutes | The model is loaded only when needed. |
| Applications analyzed per scan | 12 | Each batch of 4 takes about 5–10 s on a modern CPU. |

The context size is 3072 tokens, and Qwen3 "thinking" is disabled for latency.
</details>

<details>
<summary><b>Troubleshooting</b></summary>

| Problem | What to do |
|---------|-----------|
| Model download stalls or fails | Click **Resume** in AI Model Manager. Partial downloads continue where they stopped. Corporate proxies that block `huggingface.co` prevent downloads; use the offline installation described above. |
| "Checksum mismatch" | The file was corrupted or replaced and has been deleted. Download it again. |
| "The AI model needs about X of free memory" | Close applications or switch to Qwen3 0.6B. Rule-based analysis keeps working. |
| AI explanations are slow | Lower *Applications analyzed per scan*, use the 0.6B model, or try *GPU when available*. |
| Some processes show "access restricted" | This is expected without administrator rights. Use **Settings → Restart as administrator** for full detail. |
| Can't change a startup entry | Entries for all users (HKLM, common startup folder) need administrator rights. Scheduled tasks are changed in Task Scheduler. |
| App does not start | Check `%LOCALAPPDATA%\Vyron\logs\vyron-*.log`. A corrupt database is moved aside to `vyron.db.corrupt-*` automatically. |
| Closing the window doesn't exit | **Keep running in the notification area** is on (it turns on with automatic mode). Right-click the Vyron icon (it may be under the **^** overflow arrow) and choose **Exit Vyron**, or turn the setting off. |

Vyron's data (AI models, history, settings, logs) lives in `%LOCALAPPDATA%\Vyron`. The app installs to `%LOCALAPPDATA%\Programs\Vyron`.
</details>

## Build from source

Vyron is a native Windows app: C#, .NET 10, WinUI 3 and the Windows App SDK, with llama.cpp through LLamaSharp and SQLite through EF Core. You need the .NET SDK 10.0.100 or later; Visual Studio is optional.

```powershell
git clone https://github.com/Subho-codegeek/VyronAI.git
cd VyronAI
./scripts/build.ps1                      # build everything
./scripts/test.ps1                       # unit, integration and security tests
dotnet run --project src/Vyron.Desktop   # run the app
```

Installers, releases, signing and translations are covered in [CONTRIBUTING.md](CONTRIBUTING.md). How it all fits together is in [ARCHITECTURE.md](ARCHITECTURE.md).

## Documentation

- [ARCHITECTURE.md](ARCHITECTURE.md): modules, data flow, AI integration
- [SECURITY.md](SECURITY.md): safety model and threat model
- [PRIVACY.md](PRIVACY.md): what is stored and what is never sent
- [CONTRIBUTING.md](CONTRIBUTING.md): development workflow, releases, signing, translations
- [DEVELOPMENT_STATUS.md](DEVELOPMENT_STATUS.md): status, test results, known limitations

## Contributing

Bug reports, ideas, translations and pull requests are welcome. Start with [CONTRIBUTING.md](CONTRIBUTING.md).

- **The AI got something wrong?** In **Processes**, select the process and click **Report a wrong explanation**. It opens a pre-filled GitHub issue in your browser for you to review; nothing is sent until you submit it.
- **Found a bug?** [Open an issue](https://github.com/Subho-codegeek/VyronAI/issues/new/choose).
- **Speak one of Vyron's languages?** Translations were machine-assisted; [fixes from native speakers](https://github.com/Subho-codegeek/VyronAI/issues/new?template=translation.yml) are very welcome.
- **Have a Windows on ARM (Snapdragon) PC?** The ARM64 build hasn't been tested on real hardware yet. Install it and tell us how it went in [Discussions](https://github.com/Subho-codegeek/VyronAI/discussions).
- **Questions and ideas:** [Discussions](https://github.com/Subho-codegeek/VyronAI/discussions).

## Acknowledgements

Vyron stands on the shoulders of [Qwen3](https://huggingface.co/Qwen) (Apache-2.0, Alibaba Qwen team), [llama.cpp](https://github.com/ggml-org/llama.cpp) (MIT), [LLamaSharp](https://github.com/SciSharp/LLamaSharp) (MIT), the [Windows App SDK](https://github.com/microsoft/WindowsAppSDK) and WinUI 3, the [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) library, and [Inno Setup](https://jrsoftware.org/isinfo.php).

## License

Vyron is released under the [MIT License](LICENSE). Copyright (c) 2026 [Subhamay Paul](https://github.com/Subho-codegeek).

<p align="center">
  <b>If Vyron made your PC feel faster, give it a ⭐ so more people can find it.</b>
</p>
