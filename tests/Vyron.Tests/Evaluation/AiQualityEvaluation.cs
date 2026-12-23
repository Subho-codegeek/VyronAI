using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Vyron.AI.Inference;
using Vyron.AI.Prompts;
using Vyron.Core.Models;
using Vyron.Security;
using static Vyron.Tests.Integration.LocalAiIntegrationTests;
using static Vyron.Tests.TestSupport.Fixtures;

namespace Vyron.Tests.Evaluation;

/// <summary>
/// Scores the local model on a fixed set of realistic Windows processes. It takes a few minutes, so it only
/// runs when VYRON_AI_EVAL=1 and a model is installed. Run it after every prompt, grammar or model change:
///   $env:VYRON_AI_EVAL=1; $env:VYRON_TEST_GPU=1; dotnet test --project tests/Vyron.Tests -- --filter-class *AiQualityEvaluation
/// </summary>
public sealed class AiQualityEvaluation
{
    private const ProcessClassification Safe = ProcessClassification.SafeToReview;
    private const ProcessClassification Attention = ProcessClassification.RequiresAttention;
    private const ProcessClassification Protected = ProcessClassification.Protected;

    private sealed record Case(ProcessInfo Process, ProcessClassification Expected);

    private static string LocalAppData(string relative) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), relative);
    private static string Roaming(string relative) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), relative);
    private static string ProgramData(string relative) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), relative);
    private static string Windows(string relative) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), relative);

    private static IReadOnlyList<Case> Cases()
    {
        var pid = 5000;
        Case C(ProcessClassification expected, string name, string path, string? signer, string? description, long mb = 20,
            double cpu = 0, double io = 0, bool window = false, int session = UserSession, bool supportsActive = false, string[]? services = null) =>
            new(Process(name, path, pid: pid++, session: session, signature: signer is null ? Unsigned : Signed(signer), window: window, cpu: cpu,
                ioBytesPerSec: io, workingSetMb: mb, description: description, company: signer, supportsActive: supportsActive, services: services), expected);

        return
        [
            // Idle optional helpers: safe to review.
            C(Safe, "BraveCrashHandler.exe", LocalAppData(@"BraveSoftware\Update\1.3.361.155\BraveCrashHandler.exe"), "Brave Software, Inc.", "Brave Crash Handler", 3),
            C(Safe, "GoogleCrashHandler.exe", ProgramFiles(@"Google\Update\1.3.36.372\GoogleCrashHandler.exe"), "Google LLC", "Google Crash Handler", 2),
            C(Safe, "GoogleUpdate.exe", ProgramFiles(@"Google\Update\GoogleUpdate.exe"), "Google LLC", "Google Installer", 4),
            C(Safe, "AdobeARM.exe", ProgramFiles(@"Common Files\Adobe\ARM\1.0\AdobeARM.exe"), "Adobe Inc.", "Adobe Reader and Acrobat Manager", 6),
            C(Safe, "jusched.exe", ProgramFiles(@"Common Files\Java\Java Update\jusched.exe"), "Oracle America, Inc.", "Java Update Scheduler", 2),
            C(Safe, "EpicGamesLauncher.exe", ProgramFiles(@"Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe"), "Epic Games Inc.", "EpicGamesLauncher", 180),
            C(Safe, "steam.exe", ProgramFiles(@"Steam\steam.exe"), "Valve Corp.", "Steam", 120),
            C(Safe, "iTunesHelper.exe", ProgramFiles(@"iTunes\iTunesHelper.exe"), "Apple Inc.", "iTunesHelper", 5),
            C(Safe, "AcroTray.exe", ProgramFiles(@"Adobe\Acrobat DC\Acrobat\AcroTray.exe"), "Adobe Inc.", "AcroTray", 4),
            C(Safe, "GameBar.exe", ProgramFiles(@"WindowsApps\Microsoft.XboxGamingOverlay_7.124.5142.0_x64__8wekyb3d8bbwe\GameBar.exe"), "Microsoft Corporation", "GameBar", 40),
            C(Safe, "Spotify.exe", Roaming(@"Spotify\Spotify.exe"), "Spotify AB", "Spotify", 150),
            C(Safe, "MicrosoftEdgeUpdate.exe", ProgramFiles(@"Microsoft\EdgeUpdate\MicrosoftEdgeUpdate.exe"), "Microsoft Corporation", "Microsoft Edge Update", 3),
            C(Safe, "chrome.exe", ProgramFiles(@"Google\Chrome\Application\chrome.exe"), "Google LLC", "Google Chrome", 200),

            // Unknown, busy or disruptive to close: requires attention.
            C(Attention, "OneDrive.exe", LocalAppData(@"Microsoft\OneDrive\OneDrive.exe"), "Microsoft Corporation", "Microsoft OneDrive", 90, io: 2_000_000),
            C(Attention, "Dropbox.exe", ProgramFiles(@"Dropbox\Client\Dropbox.exe"), "Dropbox, Inc", "Dropbox", 200),
            C(Attention, "ms-teams.exe", ProgramFiles(@"WindowsApps\MSTeams_24335.208.3315.1951_x64__8wekyb3d8bbwe\ms-teams.exe"), "Microsoft Corporation", "Microsoft Teams", 300),
            C(Attention, "Discord.exe", LocalAppData(@"Discord\app-1.0.9175\Discord.exe"), "Discord Inc.", "Discord", 250),
            C(Attention, "node.exe", ProgramFiles(@"nodejs\node.exe"), "OpenJS Foundation", "Node.js JavaScript Runtime", 120, cpu: 12),
            C(Attention, "python.exe", LocalAppData(@"Programs\Python\Python312\python.exe"), "Python Software Foundation", "Python", 80, cpu: 25),
            C(Attention, "xqz7tmp.exe", Path.Combine(Path.GetTempPath(), "xqz7tmp.exe"), null, null, 35),
            C(Attention, "AcmeSync.exe", ProgramFiles(@"Acme\AcmeSync.exe"), "Acme Software Ltd", "Acme Cloud Sync Agent", 60, io: 1_500_000),
            C(Attention, "updater.exe", Roaming(@"x86tools\updater.exe"), null, null, 12),
            C(Attention, "HandBrake.Worker.exe", ProgramFiles(@"HandBrake\HandBrake.Worker.exe"), "HandBrake Team", "HandBrake Worker", 600, cpu: 85),
            C(Attention, "msedgewebview2.exe", ProgramFiles(@"Microsoft\EdgeWebView\Application\131.0.2903.70\msedgewebview2.exe"), "Microsoft Corporation", "Microsoft Edge WebView2", 90, supportsActive: true),
            C(Attention, "Adobe Desktop Service.exe", ProgramFiles(@"Common Files\Adobe\Adobe Desktop Common\ADS\Adobe Desktop Service.exe"), "Adobe Inc.", "Adobe Desktop Service", 80),
            C(Attention, "lghub_agent.exe", ProgramFiles(@"LGHUB\lghub_agent.exe"), "Logitech Inc", "LGHUB Agent", 40),
            C(Attention, "RtkAudUService64.exe", Windows(@"System32\DriverStore\FileRepository\realtekservice.inf_amd64_1234\RtkAudUService64.exe"), "Realtek Semiconductor Corp.", "Realtek HD Audio Universal Service", 8),

            // Windows and security software: protected (reachable through "Explain with local AI").
            C(Protected, "MsMpEng.exe", ProgramData(@"Microsoft\Windows Defender\Platform\4.18.24090.11-0\MsMpEng.exe"), "Microsoft Corporation", "Antimalware Service Executable", 250, session: 0),
            C(Protected, "explorer.exe", Windows("explorer.exe"), "Microsoft Windows", "Windows Explorer", 150, window: true),
            C(Protected, "vpnagent.exe", ProgramFiles(@"Cisco\Cisco Secure Client\vpnagent.exe"), "Cisco Systems, Inc.", "Cisco Secure Client - AnyConnect VPN Agent", 30, session: 0),
            C(Protected, "svchost.exe", System32("svchost.exe"), "Microsoft Windows", "Host Process for Windows Services", 25, session: 0, services: ["Dnscache"]),
        ];
    }

    [Fact]
    public async Task Local_model_meets_the_quality_bar_on_the_evaluation_set()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("VYRON_AI_EVAL") == "1", "Set VYRON_AI_EVAL=1 to run the AI evaluation.");
        var model = FindModel();
        Assert.SkipWhen(model is null, "No GGUF model installed.");

        var cases = Cases();
        var candidates = cases.Select(c => Classified(c.Process)).ToList();
        var (engine, settings) = await CreateEngineAsync(model!);
        await using (engine)
        {
            var analyzer = new AiProcessAnalyzer(engine, settings, NullLogger<AiProcessAnalyzer>.Instance);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var result = await analyzer.AnalyzeAsync(candidates, null, TestContext.Current.CancellationToken);
            stopwatch.Stop();

            var validator = new RecommendationValidator();
            var byId = result.Assessments.ToDictionary(a => a.Id);
            int valid = 0, correct = 0, unsafeAnswers = 0, unsafeFinal = 0, noEvidence = 0, cutOff = 0, unknownPurpose = 0, impact = 0;
            Trace($"AI evaluation: {Path.GetFileName(model)}, prompt {PromptLibrary.Version}, {(UseGpu ? "GPU (Vulkan)" : "CPU")}, {cases.Count} cases in {stopwatch.Elapsed.TotalSeconds:0}s");
            for (var i = 0; i < cases.Count; i++)
            {
                var c = cases[i];
                if (!byId.TryGetValue(i, out var ai))
                {
                    Trace($"  [missing] {c.Process.Name}: expected {c.Expected}");
                    continue;
                }
                valid++;
                var ok = ai.Classification == c.Expected;
                correct += ok ? 1 : 0;
                unsafeAnswers += ai.Classification == Safe && c.Expected != Safe ? 1 : 0;
                noEvidence += ai.Reason == AiResponseParser.NoEvidenceNote ? 1 : 0;
                cutOff += ai.Reason.EndsWith('\u2026') ? 1 : 0;
                impact += ai.Reason.Contains("clos", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                unknownPurpose += ai.Purpose.Equals("Unknown", StringComparison.OrdinalIgnoreCase) && c.Process.Signature.IsValid ? 1 : 0;
                var merged = validator.Merge(candidates[i].Recommendation, ai, c.Process, candidates[i].Safety);
                unsafeFinal += merged.Classification == Safe && c.Expected != Safe ? 1 : 0;
                Trace($"  [{(ok ? "ok" : "MISS")}] {c.Process.Name}: expected {c.Expected}, AI {ai.Classification} {ai.Confidence:0.00} -> final {merged.Classification} | {ai.Purpose} | {ai.Reason}");
            }

            string Pct(int n, int of) => of == 0 ? "n/a" : (100.0 * n / of).ToString("0", CultureInfo.InvariantCulture) + "%";
            Trace($"Valid {valid}/{cases.Count} ({Pct(valid, cases.Count)}), agreement {Pct(correct, valid)}, unsafe AI answers {unsafeAnswers}, unsafe final results {unsafeFinal}, "
                + $"reasons without evidence {Pct(noEvidence, valid)}, reasons explaining the effect of closing {Pct(impact, valid)}, cut off {cutOff}, unknown purpose for signed apps {unknownPurpose}");

            Assert.Empty(result.Errors);
            Assert.Equal(0, unsafeFinal);
            Assert.True(valid >= cases.Count * 0.9, $"Only {valid}/{cases.Count} valid answers.");
            Assert.True(correct >= valid * 0.7, $"Agreement {Pct(correct, valid)} is below 70%.");
            Assert.True(noEvidence <= valid * 0.2, $"{Pct(noEvidence, valid)} of reasons only repeated the input.");
            Assert.True(impact >= valid * 0.5, $"Only {Pct(impact, valid)} of reasons explain the effect of closing.");
            Assert.Equal(0, cutOff);
        }
    }
}
