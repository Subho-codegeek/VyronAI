using System.Text;
using System.Text.Json;
using Vyron.Core.Models;

namespace Vyron.AI.Inference;

public sealed record ExpectedItem(int Id, string ProcessName);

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
        if (CopiesCategoryDefinition(reason))
        {
            // Small models sometimes echo the prompt instead of explaining; that is not evidence.
            reason = "The model did not give process-specific evidence.";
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
            Purpose = Clean(purpose),
            Reason = Clean(reason),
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
