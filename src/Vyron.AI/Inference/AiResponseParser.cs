using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vyron.AI.Prompts;
using Vyron.Core.Models;

namespace Vyron.AI.Inference;

/// <param name="Evidence">Process facts given to the model (name, publisher, description, path...), used to detect reasons that only repeat them.</param>
public sealed record ExpectedItem(int Id, string ProcessName, IReadOnlyList<string>? Evidence = null);

public sealed record AiParseResult(IReadOnlyList<AiAssessment> Accepted, IReadOnlyList<string> Rejections, string? RootError);

/// <summary>
/// Strict validator for model output. The whole response is rejected if the envelope is malformed;
/// individual items are rejected if any field is missing, mistyped, out of range or inconsistent.
/// </summary>
public static class AiResponseParser
{
    private static readonly HashSet<string> AllowedItemProperties = new(StringComparer.Ordinal)
    {
        "id", "process_name", "classification", "confidence", "purpose", "reason", "resource_usage",
        "recommended_action", "risk_level", "requires_user_confirmation",
    };

    public static AiParseResult Parse(string raw, IReadOnlyList<ExpectedItem> expected, string modelId)
    {
        var rejections = new List<string>();
        var accepted = new List<AiAssessment>();
        var json = ExtractJsonObject(raw);
        if (json is null)
        {
            return new AiParseResult(accepted, rejections, "The AI response did not contain a JSON object.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
        }
        catch (JsonException ex)
        {
            return new AiParseResult(accepted, rejections, "The AI response was not valid JSON: " + ex.Message);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            {
                return new AiParseResult(accepted, rejections, "The AI response is missing the \"results\" array.");
            }

            var expectedById = expected.ToDictionary(e => e.Id);
            var seen = new HashSet<int>();
            foreach (var item in results.EnumerateArray())
            {
                var assessment = ParseItem(item, expectedById, seen, modelId, out var error);
                if (assessment is null)
                {
                    rejections.Add(error ?? "invalid item");
                }
                else
                {
                    accepted.Add(assessment);
                }
            }

            foreach (var missing in expected.Where(e => !seen.Contains(e.Id)))
            {
                rejections.Add($"No valid result for id {missing.Id} ({missing.ProcessName}).");
            }
        }

        return new AiParseResult(accepted, rejections, null);
    }

    private static AiAssessment? ParseItem(JsonElement item, Dictionary<int, ExpectedItem> expected, HashSet<int> seen, string modelId, out string? error)
    {
        error = null;
        if (item.ValueKind != JsonValueKind.Object)
        {
            error = "Result item is not an object.";
            return null;
        }

        foreach (var property in item.EnumerateObject())
        {
            if (!AllowedItemProperties.Contains(property.Name))
            {
                error = $"Unexpected property \"{property.Name}\".";
                return null;
            }
        }

        if (!TryGetInt(item, "id", out var id) || !expected.TryGetValue(id, out var exp))
        {
            error = "Missing or unknown id.";
            return null;
        }
        if (!seen.Add(id))
        {
            error = $"Duplicate result for id {id}.";
            return null;
        }
        if (!TryGetString(item, "process_name", 260, out var name) || !string.Equals(name, exp.ProcessName, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Process name mismatch for id {id}.";
            return null;
        }
        if (!TryGetEnum(item, "classification", out var classification, ParseClassification))
        {
            error = $"Invalid classification for id {id}.";
            return null;
        }
        if (!TryGetDouble(item, "confidence", out var confidence) || confidence is < 0 or > 1)
        {
            error = $"Confidence out of range for id {id}.";
            return null;
        }
        if (!TryGetString(item, "purpose", 120, out var purpose) || purpose.Length == 0)
        {
            error = $"Missing purpose for id {id}.";
            return null;
        }
        if (!TryGetString(item, "reason", 300, out var reason) || reason.Length == 0)
        {
            error = $"Missing reason for id {id}.";
            return null;
        }
        purpose = CompleteSentence(Clean(purpose), PromptLibrary.MaxPurposeLength, ellipsis: false).TrimEnd('.', ' ');
        reason = Clean(reason);
        if (CopiesCategoryDefinition(reason) || RestatesEvidence(reason, purpose, exp.Evidence))
        {
            // Small models sometimes echo the prompt or the input instead of explaining; that is not evidence.
            reason = NoEvidenceNote;
        }
        else
        {
            reason = CompleteSentence(reason, PromptLibrary.MaxReasonLength, ellipsis: true);
        }
        if (!item.TryGetProperty("resource_usage", out var usage) || usage.ValueKind != JsonValueKind.Object
            || !TryGetDouble(usage, "cpu_percent", out var cpu) || cpu is < 0 or > 100
            || !TryGetDouble(usage, "memory_mb", out var memory) || memory is < 0 or > 1_048_576)
        {
            error = $"Invalid resource_usage for id {id}.";
            return null;
        }
        if (!TryGetEnum(item, "recommended_action", out var action, ParseAction))
        {
            error = $"Invalid recommended_action for id {id}.";
            return null;
        }
        if (!TryGetEnum(item, "risk_level", out var risk, ParseRisk))
        {
            error = $"Invalid risk_level for id {id}.";
            return null;
        }
        if (!item.TryGetProperty("requires_user_confirmation", out var confirm) || confirm.ValueKind != JsonValueKind.True)
        {
            error = $"requires_user_confirmation must be true (id {id}).";
            return null;
        }
        if (!IsConsistent(classification, action))
        {
            error = $"Classification and recommended action are inconsistent for id {id}.";
            return null;
        }

        return new AiAssessment
        {
            Id = id,
            ProcessName = exp.ProcessName,
            Classification = classification,
            Confidence = confidence,
            Purpose = purpose,
            Reason = reason,
            ReportedCpuPercent = cpu,
            ReportedMemoryMb = memory,
            RecommendedAction = action,
            RiskLevel = risk,
            ModelId = modelId,
        };
    }

    internal static bool IsConsistent(ProcessClassification classification, RecommendedAction action) => classification switch
    {
        ProcessClassification.Protected => action == RecommendedAction.Keep,
        ProcessClassification.RequiresAttention => action is RecommendedAction.Monitor or RecommendedAction.Investigate or RecommendedAction.Keep,
        ProcessClassification.SafeToReview => action is RecommendedAction.ReviewTermination or RecommendedAction.Monitor,
        _ => false,
    };

    internal static string? ExtractJsonObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }
        var text = Prompts.ChatMlFormatter.StripThinking(raw);
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private static readonly string[] CategoryDefinitionPhrases =
    [
        "Windows components, security/antivirus",
        "anything required by an application in use",
        "optional background utilities, idle launchers",
        "unknown or unclear purpose, may be doing background work",
    ];

    internal static bool CopiesCategoryDefinition(string reason) =>
        CategoryDefinitionPhrases.Any(p => reason.Contains(p, StringComparison.OrdinalIgnoreCase));

    internal const string NoEvidenceNote = "The model did not give process-specific evidence.";

    // Words that show the model judged the process (state, impact, risk) rather than restating its identity.
    private static readonly string[] JudgementStems =
    [
        "idle", "busy", "active", "inactiv", "window", "cpu", "memory", "ram", "disk", "network", "activity", "usage", "using",
        "close", "closing", "safe", "risk", "need", "requir", "depend", "sync", "notif", "audio", "playing", "unsigned",
        "unknown", "unusual", "temporar", "suspicious", "restart", "reopen", "stop", "paus", "interrupt", "miss", "delay",
        "protect", "essential", "critical", "working", "load",
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "from", "this", "that", "its", "are", "was", "which", "has", "have", "process", "program",
        "application", "app", "exe", "file", "located", "signed", "folder", "part", "runs", "running", "inc", "llc", "ltd", "corp",
    };

    /// <summary>
    /// True when a reason only repeats what the model was told (name, publisher, purpose, path) without any judgement.
    /// </summary>
    internal static bool RestatesEvidence(string reason, string purpose, IReadOnlyList<string>? evidence)
    {
        if (reason.Contains('\\'))
        {
            return true;
        }
        var words = Words(reason);
        if (words.Any(w => JudgementStems.Any(s => w.StartsWith(s, StringComparison.Ordinal))))
        {
            return false;
        }
        var known = new HashSet<string>(Words(purpose), StringComparer.Ordinal);
        foreach (var fact in evidence ?? [])
        {
            known.UnionWith(Words(fact));
        }
        var repeated = words.Count(known.Contains);
        var other = words.Count(w => !known.Contains(w) && !StopWords.Contains(w));
        return repeated >= 3 && other <= 3;
    }

    private static List<string> Words(string? text) => string.IsNullOrEmpty(text)
        ? []
        : WordSplitter.Split(text.ToLowerInvariant()).Where(w => w.Length >= 3).ToList();

    private static readonly Regex WordSplitter = new(@"[^\p{L}\p{N}]+", RegexOptions.CultureInvariant);
    private static readonly Regex SentenceEnd = new(@"[.!?](?=\s|$)", RegexOptions.CultureInvariant);

    /// <summary>
    /// Repairs text that the grammar's length limit cut off, so it never ends mid-word: keeps whole sentences
    /// when that retains most of the text, otherwise cuts at the last word.
    /// </summary>
    internal static string CompleteSentence(string text, int maxLength, bool ellipsis)
    {
        if (text.Length < maxLength - 1 || text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?'))
        {
            return text;
        }
        var ends = SentenceEnd.Matches(text);
        if (ends.Count > 0 && ends[^1].Index >= text.Length * 0.4)
        {
            return text[..(ends[^1].Index + 1)];
        }
        var space = text.LastIndexOf(' ');
        var cut = (space > 0 ? text[..space] : text).TrimEnd(' ', ',', ';', ':', '-');
        return ellipsis ? cut + "…" : cut;
    }

    private static string Clean(string value)
    {
        var sb = new StringBuilder(value.Length);
        var lastSpace = false;
        foreach (var ch in value)
        {
            var c = char.IsControl(ch) || char.IsWhiteSpace(ch) ? ' ' : ch;
            if (c == ' ')
            {
                if (lastSpace)
                {
                    continue;
                }
                lastSpace = true;
            }
            else
            {
                lastSpace = false;
            }
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    private static bool TryGetInt(JsonElement e, string name, out int value)
    {
        value = 0;
        return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out value);
    }

    private static bool TryGetDouble(JsonElement e, string name, out double value)
    {
        value = 0;
        return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out value) && double.IsFinite(value);
    }

    private static bool TryGetString(JsonElement e, string name, int maxLength, out string value)
    {
        value = string.Empty;
        if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.String)
        {
            return false;
        }
        value = p.GetString() ?? string.Empty;
        return value.Length <= maxLength;
    }

    private static bool TryGetEnum<T>(JsonElement e, string name, out T value, Func<string, T?> parse) where T : struct
    {
        value = default;
        if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.String || parse(p.GetString() ?? string.Empty) is not { } parsed)
        {
            return false;
        }
        value = parsed;
        return true;
    }

    private static ProcessClassification? ParseClassification(string s) => s switch
    {
        "SAFE_TO_REVIEW" => ProcessClassification.SafeToReview,
        "REQUIRES_ATTENTION" => ProcessClassification.RequiresAttention,
        "PROTECTED" => ProcessClassification.Protected,
        _ => null,
    };

    private static RecommendedAction? ParseAction(string s) => s switch
    {
        "KEEP" => RecommendedAction.Keep,
        "MONITOR" => RecommendedAction.Monitor,
        "INVESTIGATE" => RecommendedAction.Investigate,
        "REVIEW_TERMINATION" => RecommendedAction.ReviewTermination,
        _ => null,
    };

    private static RiskLevel? ParseRisk(string s) => s switch
    {
        "LOW" => RiskLevel.Low,
        "MEDIUM" => RiskLevel.Medium,
        "HIGH" => RiskLevel.High,
        "CRITICAL" => RiskLevel.Critical,
        _ => null,
    };
}
