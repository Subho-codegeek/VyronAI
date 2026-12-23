using Vyron.Core.Models;
using Vyron.Core.Rules;
using Vyron.Infrastructure.Feedback;
using Vyron.Infrastructure.Updates;
using static Vyron.Tests.TestSupport.Fixtures;

namespace Vyron.Tests.Unit;

public sealed class AiFeedbackLinkTests
{
    private static ClassifiedProcess Brave(bool withAi)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var p = Process("BraveCrashHandler.exe", Path.Combine(profile, @"AppData\Local\BraveSoftware\Update\BraveCrashHandler.exe"),
            signature: Signed("Brave Software, Inc."), description: "Brave Crash Handler", workingSetMb: 3);
        var safety = Policy().Evaluate(p, Context());
        var rule = new RuleBasedClassifier().Classify(p, safety, 15, 800);
        return new ClassifiedProcess(p, safety, withAi
            ? rule with
            {
                Ai = new AiAssessment
                {
                    Id = 0,
                    ProcessName = p.Name,
                    Classification = ProcessClassification.SafeToReview,
                    Confidence = 0.9,
                    Purpose = "Crash reporting helper for the Brave browser",
                    Reason = "Idle with no window & low memory use.",
                    RecommendedAction = RecommendedAction.ReviewTermination,
                    RiskLevel = RiskLevel.Low,
                    ReportedMemoryMb = 3,
                    ModelId = "qwen3-1.7b-q4_k_m",
                },
            }
            : rule);
    }

    [Fact]
    public void Link_prefills_the_ai_issue_form_without_the_user_profile_path()
    {
        var url = AiFeedbackLink.Build(Brave(withAi: true), "1.0.1", "2026.12.2");

        Assert.StartsWith(UpdateChecker.RepositoryUrl + "/issues/new?template=ai-explanation.yml&", url);
        Assert.True(url.Length < 8000, $"URL is {url.Length} characters.");
        Assert.DoesNotContain(" ", url);
        Assert.Contains("Reason%3A%20Idle%20with%20no%20window%20%26%20low%20memory%20use.", url);

        var decoded = Uri.UnescapeDataString(url);
        Assert.Contains("&process=BraveCrashHandler.exe&", decoded);
        Assert.Contains("model qwen3-1.7b-q4_k_m, prompt 2026.12.2", decoded);
        Assert.Contains(@"%USERPROFILE%\AppData\Local\BraveSoftware", decoded);
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), decoded, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Link_requires_an_ai_assessment() =>
        Assert.Throws<ArgumentException>(() => AiFeedbackLink.Build(Brave(withAi: false), "1.0.1", "2026.12.2"));
}
