# Contributing

## Setup

1. Install the .NET SDK 10.0.100 or later. A per-user install is fine. Make sure `dotnet --version` resolves to 10.x.
2. `dotnet tool restore` (provides `dotnet-ef`).
3. `./scripts/build.ps1`, then `./scripts/test.ps1`.

Real-model tests in `Integration/LocalAiIntegrationTests.cs` run when a verified model is installed (run the app once and download one). Otherwise they skip. Set `VYRON_TEST_MODEL` to use a specific `.gguf`, `VYRON_TEST_GPU=1` to run them on Vulkan, and `VYRON_TEST_TRACE` to a file path to log model output.

### AI quality evaluation

`Evaluation/AiQualityEvaluation.cs` scores the local model on 31 realistic Windows processes: valid answers, agreement with the expected category, unsafe answers, reasons that only repeat the input, reasons that explain the effect of closing, and text cut off by the length limit. It takes about a minute on a GPU, so it only runs when asked:

```powershell
$env:VYRON_AI_EVAL = 1; $env:VYRON_TEST_GPU = 1; $env:VYRON_TEST_TRACE = "$env:TEMP\vyron-eval.txt"
dotnet test --project tests/Vyron.Tests/Vyron.Tests.csproj --filter-class "*AiQualityEvaluation"
```

Run it before and after every change to a prompt, grammar or model, and include both summary lines in the pull request. When a user reports a wrong explanation, add that process to the evaluation set.

UI checks: `scripts/ui-invoke.ps1` (navigate or click by accessible name), `scripts/capture-window.ps1` (screenshot) and `scripts/a11y-audit.ps1` (finds unnamed controls) drive the running app through UI Automation.

Set `VYRON_DATA_DIR` to use a separate data directory, for example for testing.

## Building installers

```powershell
./scripts/publish.ps1             # self-contained Release builds to artifacts\publish\win-x64 and win-arm64
./scripts/package-installer.ps1   # publish + Vyron-Setup-x64.exe, Vyron-Setup-arm64.exe and SHA256SUMS.txt in artifacts\installer
```

The installers need Inno Setup 6: `winget install --id JRSoftware.InnoSetup --scope user`. Inno Setup is free, but its license *requests* that commercial users buy a commercial license. ARM64 builds are cross-compiled on x64 and run CPU inference only (the Vulkan backend is x64-only). Installer file names carry no version so that `releases/latest/download/...` links keep working.

## Releasing

1. Bump `<Version>` in `Directory.Build.props` (for example `1.0.1`).
2. Commit, then push a matching tag: `git tag v1.0.1` and `git push origin v1.0.1`.
3. The **Release** workflow tests the code, builds both installers on GitHub, and publishes a GitHub release with `SHA256SUMS.txt`. Vyron's **Settings → About → Check for updates** then offers the new version to users.

### Signing

`./scripts/package-installer.ps1 -Sign` signs Vyron's own binaries, both installers and their uninstallers through [scripts/sign.ps1](scripts/sign.ps1). Configure one method first:

- Certificate in the Windows certificate store (hardware token, or a cloud HSM that exposes one, such as Certum SimplySign or SSL.com eSigner): `$env:VYRON_SIGN_CERT_THUMBPRINT = '<thumbprint>'`
- Microsoft Artifact Signing: `$env:VYRON_SIGN_DLIB = '<path>\Azure.CodeSigning.Dlib.dll'` and `$env:VYRON_SIGN_METADATA = '<path>\metadata.json'`

Optionally set `$env:VYRON_SIGN_TIMESTAMP` to your provider's RFC 3161 timestamp URL.

## Translations

UI text lives in `src/Vyron.Desktop/Strings/<language>/Resources.resw` (XAML uses `x:Uid`, code uses `Loc.Get`/`Loc.Format`/`Loc.Plural`). After adding or changing English strings, update every language and run `./scripts/check-translation.ps1 -Language <tag>` to catch missing keys or broken `{0}` placeholders (CI runs it for every language). The translations were machine-assisted; corrections from native speakers are very welcome.

## Conventions

- Central package versions are in `Directory.Packages.props`, and shared settings in `Directory.Build.props` (nullable on, warnings must stay at zero).
- Domain types and interfaces belong in `Vyron.Core`. Windows-specific code goes in the module that owns it.
- New native calls use `LibraryImport` in a `Native/` folder, with the minimal access rights needed. The security tests check for forbidden APIs.
- Any change that affects what can be terminated must include tests in `Unit/SafetyAndClassificationTests.cs` or `Security/`.
- UI logic goes in ViewModels (CommunityToolkit.Mvvm). Use `ThemeResource` brushes only. Give icon-only buttons an `AutomationProperties.Name`.
- Database changes: `dotnet ef migrations add <Name> --project src/Vyron.Infrastructure`.
- Model manifest changes must pin a repository revision and include the exact size and SHA-256.

## Pull requests

Keep PRs focused, describe user-visible changes, and include test results (`./scripts/test.ps1`).
