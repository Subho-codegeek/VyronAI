using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Vyron.Core.Models;
using Vyron.Core.Utilities;

namespace Vyron.Desktop.Helpers;

/// <summary>Pure formatting functions used directly from x:Bind.</summary>
public static class UiFormat
{
    public static string Bytes(long bytes) => Format.Bytes(bytes);

    public static string Size(double bytes) => Format.Bytes(bytes);

    public static string Rate(double bytesPerSecond) => Format.Rate(bytesPerSecond);

    public static string Percent(double value) => Format.Percent(value);

    public static string Megabytes(long bytes) => Format.Megabytes(bytes);

    public static string Duration(TimeSpan span)
    {
        if (span.TotalSeconds < 1)
        {
            return Loc.Get("Format_DurationUnderSecond");
        }
        if (span.TotalMinutes < 1)
        {
            return Loc.Format("Format_DurationSeconds", (int)span.TotalSeconds);
        }
        if (span.TotalHours < 1)
        {
            return Loc.Format("Format_DurationMinutes", (int)span.TotalMinutes, span.Seconds);
        }
        if (span.TotalDays < 1)
        {
            return Loc.Format("Format_DurationHours", (int)span.TotalHours, span.Minutes);
        }
        return Loc.Format("Format_DurationDays", (int)span.TotalDays, span.Hours);
    }

    public static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility CollapsedIf(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleIfText(string? value) => string.IsNullOrWhiteSpace(value) ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleIfPositive(int value) => value > 0 ? Visibility.Visible : Visibility.Collapsed;

    public static bool Not(bool value) => !value;

    public static string ClassificationText(ProcessClassification value) => value switch
    {
        ProcessClassification.SafeToReview => Loc.Get("Format_ClassSafeToReview"),
        ProcessClassification.RequiresAttention => Loc.Get("Format_ClassRequiresAttention"),
        _ => Loc.Get("Format_ClassProtected"),
    };

    public static string RiskText(RiskLevel risk) => risk switch
    {
        RiskLevel.Low => Loc.Get("Format_RiskLow"),
        RiskLevel.Medium => Loc.Get("Format_RiskMedium"),
        RiskLevel.High => Loc.Get("Format_RiskHigh"),
        _ => Loc.Get("Format_RiskCritical"),
    };

    // A small model's self-reported probability is not calibrated, so show a coarse level instead of a percentage.
    public static string ConfidenceText(double confidence) => confidence switch
    {
        >= 0.85 => Loc.Get("Format_ConfidenceHigh"),
        >= 0.6 => Loc.Get("Format_ConfidenceMedium"),
        _ => Loc.Get("Format_ConfidenceLow"),
    };

    public static string ActionText(RecommendedAction action) => action switch
    {
        RecommendedAction.ReviewTermination => Loc.Get("Format_ActionReviewClosing"),
        RecommendedAction.Monitor => Loc.Get("Format_ActionMonitor"),
        RecommendedAction.Investigate => Loc.Get("Format_ActionInvestigate"),
        _ => Loc.Get("Format_ActionKeepRunning"),
    };

    public static string KindText(ApplicationKind kind) => kind switch
    {
        ApplicationKind.WindowsCore => Loc.Get("Format_KindWindowsCore"),
        ApplicationKind.WindowsComponent => Loc.Get("Format_KindWindowsComponent"),
        ApplicationKind.Security => Loc.Get("Format_KindSecurity"),
        ApplicationKind.ServiceHost => Loc.Get("Format_KindService"),
        ApplicationKind.ActiveApplication => Loc.Get("Format_KindOpenApp"),
        ApplicationKind.BackgroundApplication => Loc.Get("Format_KindBackgroundApp"),
        ApplicationKind.Updater => Loc.Get("Format_KindUpdater"),
        ApplicationKind.GameLauncher => Loc.Get("Format_KindGameLauncher"),
        ApplicationKind.CloudSync => Loc.Get("Format_KindCloudSync"),
        ApplicationKind.Communication => Loc.Get("Format_KindCommunication"),
        ApplicationKind.HardwareUtility => Loc.Get("Format_KindHardwareUtility"),
        ApplicationKind.MediaPlayer => Loc.Get("Format_KindMedia"),
        ApplicationKind.DeveloperTool => Loc.Get("Format_KindDeveloperTool"),
        _ => Loc.Get("Format_KindUnknown"),
    };

    public static string SourceText(RecommendationSource source) => source switch
    {
        RecommendationSource.SafetyRules => Loc.Get("Format_SourceSafetyRules"),
        RecommendationSource.KnowledgeBase => Loc.Get("Format_SourceKnowledgeBase"),
        RecommendationSource.LocalAi => Loc.Get("Format_SourceLocalAi"),
        _ => Loc.Get("Format_SourceHeuristics"),
    };

    public static string SignatureText(SignatureInfo signature) => signature.State switch
    {
        SignatureState.Valid => signature.IsCatalogSigned ? Loc.Format("Format_SignedCatalogBy", signature.SignerName) : Loc.Format("Format_SignedBy", signature.SignerName),
        SignatureState.NotSigned => Loc.Get("Format_SignatureNotSigned"),
        SignatureState.Invalid => Loc.Get("Format_SignatureInvalid"),
        SignatureState.Unavailable => Loc.Get("Format_SignatureUnavailable"),
        _ => Loc.Get("Format_SignatureNotChecked"),
    };

    public static string OutcomeText(ActionOutcome outcome) => outcome switch
    {
        ActionOutcome.Succeeded => Loc.Get("Format_OutcomeSucceeded"),
        ActionOutcome.Failed => Loc.Get("Format_OutcomeFailed"),
        ActionOutcome.Rejected => Loc.Get("Format_OutcomeRejected"),
        ActionOutcome.Skipped => Loc.Get("Format_OutcomeSkipped"),
        _ => Loc.Get("Format_OutcomeCancelled"),
    };

    public static Brush OutcomeForeground(ActionOutcome outcome) => Resource(outcome switch
    {
        ActionOutcome.Succeeded => "SystemFillColorSuccessBrush",
        ActionOutcome.Failed => "SystemFillColorCriticalBrush",
        ActionOutcome.Rejected => "SystemFillColorCautionBrush",
        _ => "TextFillColorSecondaryBrush",
    });

    public static string Time(DateTimeOffset value) => value.LocalDateTime.ToString("g");

    public static string Join(IReadOnlyList<string> items) => items.Count == 0 ? string.Empty : string.Join(Environment.NewLine, items.Select(i => "• " + i));

    public static Brush Resource(string key) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Microsoft.UI.Colors.Gray);
}
