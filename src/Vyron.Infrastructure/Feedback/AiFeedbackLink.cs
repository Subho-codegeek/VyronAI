using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Vyron.Core.Models;
using Vyron.Core.Utilities;
using Vyron.Infrastructure.Updates;

namespace Vyron.Infrastructure.Feedback;

/// <summary>
/// Builds a link to a pre-filled GitHub issue about an AI explanation. Opening the link sends nothing:
/// the user reviews and edits the issue in the browser and decides whether to submit it.
/// </summary>
public static class AiFeedbackLink
{
    public const string TemplateFile = "ai-explanation.yml";
    private const int MaxFieldLength = 1200;

    public static string Build(ClassifiedProcess item, string appVersion, string promptVersion)
    {
        var p = item.Process;
        var r = item.Recommendation;
        var ai = r.Ai ?? throw new ArgumentException("The process has no AI assessment.", nameof(item));
        var inv = CultureInfo.InvariantCulture;

        var details = new StringBuilder()
            .AppendLine(inv, $"Publisher: {p.Publisher ?? "unknown"} (signature: {p.Signature.State})")
            .AppendLine(inv, $"Description: {p.Description ?? p.ProductName ?? "none"}")
            .AppendLine(inv, $"Path: {Format.AnonymizePath(p.ExecutablePath) ?? "unavailable"}")
            .AppendLine(inv, $"Resources: {p.CpuPercent:0.0}% CPU, {p.WorkingSetMb:0} MB, visible window: {(p.HasVisibleWindow ? "yes" : "no")}")
            .Append(inv, $"Vyron result: {r.Classification}, {r.Risk} risk, source: {r.Source}");

        var explanation = new StringBuilder()
            .AppendLine(inv, $"Classification: {ai.Classification} (confidence {ai.Confidence:0.00}, {ai.RiskLevel} risk)")
            .AppendLine(inv, $"Purpose: {ai.Purpose}")
            .Append(inv, $"Reason: {ai.Reason}");
        if (r.AiOverrideReason is { } note)
        {
            explanation.AppendLine().Append(inv, $"Safety engine: {note}");
        }

        var fields = new (string Id, string Value)[]
        {
            ("template", TemplateFile),
            ("title", $"AI explanation: {p.Name}"),
            ("process", p.Name),
            ("details", details.ToString()),
            ("ai_explanation", explanation.ToString()),
            ("environment", $"Vyron {appVersion}, model {ai.ModelId}, prompt {promptVersion}, Windows {Environment.OSVersion.Version} {RuntimeInformation.OSArchitecture}"),
        };
        return UpdateChecker.RepositoryUrl + "/issues/new?"
            + string.Join('&', fields.Select(f => f.Id + "=" + Uri.EscapeDataString(Format.Truncate(f.Value, MaxFieldLength))));
    }
}
