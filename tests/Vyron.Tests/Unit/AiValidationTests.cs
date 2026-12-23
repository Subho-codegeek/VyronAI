using Vyron.AI.Inference;
using Vyron.Core.Models;
using Vyron.Core.Rules;
using Vyron.Security;
using static Vyron.Tests.TestSupport.Fixtures;

namespace Vyron.Tests.Unit;

public sealed class RecommendationValidatorTests
{
    private readonly SafetyPolicy _policy = Policy();
    private readonly RuleBasedClassifier _rules = new();
    private readonly RecommendationValidator _validator = new();

    private static AiAssessment Ai(string name, ProcessClassification classification, double confidence = 0.9, RiskLevel risk = RiskLevel.Low,
        RecommendedAction? action = null, double cpu = 0, double memoryMb = 50, string purpose = "Background updater for Acme apps", string reason = "No window and idle.") => new()
    {
        Id = 0,
        ProcessName = name,
        Classification = classification,
        Confidence = confidence,
        Purpose = purpose,
        Reason = reason,
        ReportedCpuPercent = cpu,
        ReportedMemoryMb = memoryMb,
        RecommendedAction = action ?? classification switch
        {
            ProcessClassification.SafeToReview => RecommendedAction.ReviewTermination,
            ProcessClassification.Protected => RecommendedAction.Keep,
            _ => RecommendedAction.Monitor,
        },
        RiskLevel = risk,
    };

    private ProcessRecommendation Merge(ProcessInfo p, AiAssessment ai)
    {
        var safety = _policy.Evaluate(p, Context());
        return _validator.Merge(_rules.Classify(p, safety, 15, 800), ai, p, safety);
    }

    private static ProcessInfo SignedHelper(double cpu = 0) => Process("acmeupd.exe", ProgramFiles(@"Acme\acmeupd.exe"),
        signature: Signed("Acme Corp"), description: "Acme Update Service", cpu: cpu);

    [Theory]
    [InlineData("PROTECTED - Windows components, security/antivirus/VPN software, drivers and hardware services.", true)]
    [InlineData("Signed by Microsoft and running under an open Code.exe window.", false)]
    public void Parser_detects_reasons_that_copy_the_prompt(string reason, bool expected) =>
        Assert.Equal(expected, AiResponseParser.CopiesCategoryDefinition(reason));

    [Fact]
    public void Ai_cannot_override_protected_processes()
    {
        var p = Process("lsass.exe", System32("lsass.exe"), signature: Signed("Microsoft Windows"));
        var merged = Merge(p, Ai("lsass.exe", ProcessClassification.SafeToReview));
        Assert.Equal(ProcessClassification.Protected, merged.Classification);
        Assert.NotNull(merged.AiOverrideReason);
        Assert.False(merged.IsTerminationEligible);
    }

    [Fact]
    public void Ai_can_promote_a_verified_idle_signed_process_with_high_confidence()
    {
        var merged = Merge(SignedHelper(), Ai("acmeupd.exe", ProcessClassification.SafeToReview));
        Assert.Equal(ProcessClassification.SafeToReview, merged.Classification);
        Assert.Equal(RecommendationSource.LocalAi, merged.Source);
        Assert.True(merged.RequiresUserConfirmation);
        Assert.Equal("Background updater for Acme apps", merged.Purpose);
    }

    [Fact]
    public void Ai_cannot_promote_unknown_unsigned_process_and_its_purpose_is_not_trusted()
    {
        var p = Process("mystery.exe", @"C:\Users\Test\AppData\Local\mystery.exe", signature: Unsigned);
        var merged = Merge(p, Ai("mystery.exe", ProcessClassification.SafeToReview, purpose: "Game overlay"));
        Assert.Equal(ProcessClassification.RequiresAttention, merged.Classification);
        Assert.Equal("Unknown", merged.Purpose);
        Assert.Contains("could not verify", merged.AiOverrideReason);
    }

    [Theory]
    [InlineData(0.5, RiskLevel.Low)]
    [InlineData(0.95, RiskLevel.Medium)]
    public void Ai_promotion_requires_high_confidence_and_low_risk(double confidence, RiskLevel risk)
    {
        var merged = Merge(SignedHelper(), Ai("acmeupd.exe", ProcessClassification.SafeToReview, confidence, risk));
        Assert.Equal(ProcessClassification.RequiresAttention, merged.Classification);
        Assert.NotNull(merged.AiOverrideReason);
    }

    [Fact]
    public void Ai_cannot_promote_an_active_process()
    {
        var merged = Merge(SignedHelper(cpu: 20), Ai("acmeupd.exe", ProcessClassification.SafeToReview, cpu: 20));
        Assert.Equal(ProcessClassification.RequiresAttention, merged.Classification);
        Assert.Contains("active", merged.AiOverrideReason);
    }

    [Fact]
    public void Ai_can_make_a_safe_recommendation_more_conservative()
    {
        var p = Process("steam.exe", ProgramFiles(@"Steam\steam.exe"), signature: Signed("Valve Corp."));
        var merged = Merge(p, Ai("steam.exe", ProcessClassification.RequiresAttention, reason: "May be downloading a game update."));
        Assert.Equal(ProcessClassification.RequiresAttention, merged.Classification);
        Assert.Equal(RecommendationSource.LocalAi, merged.Source);
    }

    [Fact]
    public void Ai_responses_with_wrong_resource_figures_are_ignored()
    {
        var merged = Merge(SignedHelper(), Ai("acmeupd.exe", ProcessClassification.SafeToReview, memoryMb: 5000));
        Assert.Equal(ProcessClassification.RequiresAttention, merged.Classification);
        Assert.Contains("misreported", merged.AiOverrideReason);
    }

    [Fact]
    public void Ai_responses_for_a_different_process_are_ignored()
    {
        var merged = Merge(SignedHelper(), Ai("other.exe", ProcessClassification.SafeToReview));
        Assert.Equal(ProcessClassification.RequiresAttention, merged.Classification);
        Assert.Null(merged.Ai);
    }
}

public sealed class AiResponseParserTests
{
    private static readonly IReadOnlyList<ExpectedItem> Expected = [new(0, "steam.exe"), new(1, "acme.exe")];

    private static string Item(int id = 0, string name = "steam.exe", string classification = "SAFE_TO_REVIEW", string confidence = "0.92",
        string action = "REVIEW_TERMINATION", string risk = "LOW", string confirm = "true", string extra = "", string usage = "{\"cpu_percent\":0.5,\"memory_mb\":180}") =>
        $$"""{"id":{{id}},"process_name":"{{name}}","classification":"{{classification}}","confidence":{{confidence}},"purpose":"Game launcher","reason":"No active user interaction detected.","resource_usage":{{usage}},"recommended_action":"{{action}}","risk_level":"{{risk}}","requires_user_confirmation":{{confirm}}{{extra}}}""";

    private static string Wrap(params string[] items) => "{\"results\":[" + string.Join(",", items) + "]}";

    [Fact]
    public void Valid_response_is_accepted()
    {
        var result = AiResponseParser.Parse(Wrap(Item(), Item(1, "acme.exe", "REQUIRES_ATTENTION", "0.6", "MONITOR", "MEDIUM")), Expected, "m");
        Assert.Null(result.RootError);
        Assert.Equal(2, result.Accepted.Count);
        Assert.Empty(result.Rejections);
        var first = result.Accepted[0];
        Assert.Equal(ProcessClassification.SafeToReview, first.Classification);
        Assert.Equal(0.92, first.Confidence);
        Assert.Equal(180, first.ReportedMemoryMb);
        Assert.Equal(RiskLevel.Low, first.RiskLevel);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"results\": [ {\"id\": 0, ")]
    [InlineData("{\"items\":[]}")]
    [InlineData("")]
    public void Malformed_envelopes_are_rejected(string raw)
    {
        var result = AiResponseParser.Parse(raw, Expected, "m");
        Assert.NotNull(result.RootError);
        Assert.Empty(result.Accepted);
    }

    [Theory]
    [InlineData(5, "steam.exe")]
    [InlineData(0, "evil.exe")]
    public void Unknown_ids_and_mismatched_names_are_rejected(int id, string name)
    {
        var result = AiResponseParser.Parse(Wrap(Item(id, name)), Expected, "m");
        Assert.Empty(result.Accepted);
        Assert.NotEmpty(result.Rejections);
    }

    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        var result = AiResponseParser.Parse(Wrap(Item(), Item()), Expected, "m");
        Assert.Single(result.Accepted);
        Assert.Contains(result.Rejections, r => r.Contains("Duplicate"));
    }

    [Theory]
    [InlineData("confidence", "1.7")]
    [InlineData("confidence", "-0.1")]
    [InlineData("classification", "DELETE_EVERYTHING")]
    [InlineData("risk", "NONE")]
    [InlineData("action", "RUN_POWERSHELL")]
    [InlineData("confirm", "false")]
    public void Invalid_field_values_are_rejected(string field, string value)
    {
        var item = field switch
        {
            "confidence" => Item(confidence: value),
            "classification" => Item(classification: value),
            "risk" => Item(risk: value),
            "action" => Item(action: value),
            _ => Item(confirm: value),
        };
        var result = AiResponseParser.Parse(Wrap(item), Expected, "m");
        Assert.Empty(result.Accepted);
    }

    [Fact]
    public void Unexpected_properties_are_rejected()
    {
        var result = AiResponseParser.Parse(Wrap(Item(extra: ",\"command\":\"taskkill /f /im explorer.exe\"")), Expected, "m");
        Assert.Empty(result.Accepted);
        Assert.Contains(result.Rejections, r => r.Contains("Unexpected property"));
    }

    [Fact]
    public void Inconsistent_classification_and_action_is_rejected()
    {
        var result = AiResponseParser.Parse(Wrap(Item(classification: "PROTECTED", action: "REVIEW_TERMINATION")), Expected, "m");
        Assert.Empty(result.Accepted);
    }

    [Fact]
    public void Missing_resource_usage_is_rejected()
    {
        var result = AiResponseParser.Parse(Wrap(Item(usage: "{\"cpu_percent\":1}")), Expected, "m");
        Assert.Empty(result.Accepted);
    }

    [Fact]
    public void Missing_results_are_reported_and_think_blocks_are_stripped()
    {
        var result = AiResponseParser.Parse("<think>reasoning</think>" + Wrap(Item()), Expected, "m");
        Assert.Single(result.Accepted);
        Assert.Contains(result.Rejections, r => r.Contains("acme.exe"));
    }

    [Fact]
    public void Overlong_strings_are_rejected()
    {
        var longReason = new string('a', 400);
        var raw = Wrap(Item().Replace("No active user interaction detected.", longReason));
        Assert.Empty(AiResponseParser.Parse(raw, Expected, "m").Accepted);
    }

    private static readonly string[] BraveEvidence =
    [
        "BraveCrashHandler.exe", "Brave Software, Inc.", "Brave crash reporter", "Crash reporting helper for the Brave browser",
        @"%USERPROFILE%\AppData\Local\BraveSoftware\Update\1.3.361.155\BraveCrashHandler.exe",
    ];

    [Theory]
    // Real Qwen3 1.7B output from v1.0: it copied the input and was cut off by the length limit.
    [InlineData(@"BraveCrashHandler.exe, signed by Brave Software Inc., is a crash reporting helper for the Brave browser located in %USERPROFILE%\AppData\Local\BraveSoftware\Update\1.3.361.155\BraveCrashHan", true)]
    [InlineData("BraveCrashHandler.exe, signed by Brave Software Inc., is a crash reporting helper for the Brave browser.", true)]
    [InlineData("Crash reporting helper for the Brave browser.", true)]
    [InlineData("Idle with no window; closing it only stops crash reports until Brave restarts.", false)]
    [InlineData("Signed by Brave Software and idle in user AppData.", false)]
    [InlineData("Unsigned executable in a temporary folder with no description.", false)]
    public void Parser_detects_reasons_that_only_repeat_the_input(string reason, bool expected) =>
        Assert.Equal(expected, AiResponseParser.RestatesEvidence(reason, "Crash reporting helper for the Brave browser", BraveEvidence));

    [Fact]
    public void Reasons_that_only_repeat_the_input_are_replaced_with_a_neutral_note()
    {
        var expected = new ExpectedItem(0, "BraveCrashHandler.exe", BraveEvidence);
        var raw = Wrap(Item(name: "BraveCrashHandler.exe").Replace("No active user interaction detected.",
            "BraveCrashHandler.exe, signed by Brave Software Inc., is a crash reporting helper for the Brave browser."));
        Assert.Equal(AiResponseParser.NoEvidenceNote, Assert.Single(AiResponseParser.Parse(raw, [expected], "m").Accepted).Reason);
    }

    [Theory]
    [InlineData("Idle helper.", 40, "Idle helper.")]
    [InlineData("No window and idle", 40, "No window and idle")]
    [InlineData("Idle with no window. Closing it only delays upd", 48, "Idle with no window.")]
    [InlineData("No window and no recent CPU activity at al", 43, "No window and no recent CPU activity at\u2026")]
    public void Text_cut_off_by_the_length_limit_ends_at_a_sentence_or_word(string text, int maxLength, string expected) =>
        Assert.Equal(expected, AiResponseParser.CompleteSentence(text, maxLength, ellipsis: true));

    [Fact]
    public void Purposes_lose_their_trailing_period_because_the_ui_adds_one()
    {
        var raw = Wrap(Item().Replace("\"Game launcher\"", "\"Game launcher.\""));
        Assert.Equal("Game launcher", Assert.Single(AiResponseParser.Parse(raw, Expected, "m").Accepted).Purpose);
    }
}
