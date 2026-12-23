using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Vyron.Core.Models;
using Vyron.Core.Utilities;
using Vyron.Desktop.Helpers;

namespace Vyron.Desktop.ViewModels;

public sealed partial class ProcessRowViewModel : ObservableObject
{
    public ProcessRowViewModel(ClassifiedProcess source) => Source = source;

    public ClassifiedProcess Source { get; private set; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    public ProcessIdentity Identity => Source.Process.Identity;
    public ProcessInfo Process => Source.Process;
    public ProcessRecommendation Recommendation => Source.Recommendation;

    public string Name => Process.Name;
    public int Pid => Process.ProcessId;
    public string PidText => Process.ProcessId.ToString(CultureInfo.InvariantCulture);
    public double Cpu => Process.CpuPercent;
    public string CpuText => Process.HasCpuSample ? Process.CpuPercent.ToString("0.0", CultureInfo.CurrentCulture) + "%" : "—";
    public long Memory => Process.WorkingSetBytes;
    public string MemoryText => Format.Megabytes(Process.WorkingSetBytes);
    public string Publisher => Process.Publisher ?? Loc.Get("Processes_PublisherUnknown");
    public string KindText => UiFormat.KindText(Recommendation.Kind);
    public ProcessClassification Classification => Recommendation.Classification;
    public bool IsSafe => Classification == ProcessClassification.SafeToReview;
    public bool IsAttention => Classification == ProcessClassification.RequiresAttention;
    public bool IsProtected => Classification == ProcessClassification.Protected;
    public string ClassificationText => UiFormat.ClassificationText(Classification);
    public string RiskText => UiFormat.RiskText(Recommendation.Risk);
    public string ActionText => UiFormat.ActionText(Recommendation.Action);
    public bool IsEligible => Recommendation.IsTerminationEligible && !IsProtected;

    public string Purpose => Recommendation.Purpose;
    public string Reason => Recommendation.Reason;
    public string SourceText => Loc.Format("Processes_SourceWithConfidence", UiFormat.SourceText(Recommendation.Source), UiFormat.ConfidenceText(Recommendation.Confidence));
    public string WarningsText => UiFormat.Join(Recommendation.Warnings);
    public string ProtectionText => UiFormat.Join(Recommendation.ProtectionReasons);
    public string EligibilityText => IsEligible
        ? Loc.Get("Processes_EligibleText")
        : Recommendation.IneligibilityReason ?? Loc.Get("Processes_NotEligibleText");
    public string AiText => Recommendation.Ai is { } ai
        ? Loc.Format("Processes_AiSummary", UiFormat.ClassificationText(ai.Classification), UiFormat.ConfidenceText(ai.Confidence), UiFormat.RiskText(ai.RiskLevel).ToLowerInvariant(), ai.Purpose, ai.Reason)
        : string.Empty;
    public string AiOverrideText => Recommendation.AiOverrideReason ?? string.Empty;
    public string PathText => Process.ExecutablePath ?? Loc.Get("Processes_PathUnavailable");
    public string DescriptionText => Process.Description ?? Process.ProductName ?? Loc.Get("Processes_NoDescription");
    public string SignatureText => UiFormat.SignatureText(Process.Signature);
    public string StartedText => Process.StartTime is { } s ? Loc.Format("Processes_StartedAgo", s.LocalDateTime, UiFormat.Duration(DateTimeOffset.Now - s)) : Loc.Get("Processes_StartedUnknown");
    public string ServicesText => Process.HostsServices ? string.Join(", ", Process.ServiceNames) : Loc.Get("Processes_ServicesNone");
    public string ParentText => Process.ParentProcessName is { } parent ? Loc.Format("Processes_ParentWithPid", parent, Process.ParentProcessId) : Loc.Get("Processes_ParentNotRunning");
    public string WindowText => Process.HasVisibleWindow
        ? Process.IsForeground ? Loc.Get("Processes_WindowVisibleForeground") : Loc.Get("Processes_WindowVisible")
        : Process.ActiveApplicationName is { } app ? Loc.Format("Processes_WindowPartOf", app) : Loc.Get("Processes_WindowNone");
    public string ResourceDetail => Loc.Format("Processes_ResourceDetail", Format.Bytes(Process.WorkingSetBytes), Format.Bytes(Process.PrivateBytes), Format.Rate(Process.IoTotalBytesPerSec), Process.ThreadCount);
    public string ResponsivenessText => Process.IsResponding ? Loc.Get("Processes_Responding") : Loc.Get("Processes_NotResponding");
    public string SessionText => Process.SessionId == 0 ? Loc.Get("Processes_SessionServices") : Loc.Format("Processes_SessionNumber", Process.SessionId);

    public bool Matches(string search) =>
        Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || Publisher.Contains(search, StringComparison.OrdinalIgnoreCase)
        || (Process.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
        || PidText == search;

    public void Update(ClassifiedProcess source)
    {
        Source = source;
        if (!IsEligible)
        {
            IsChecked = false;
        }
        OnPropertyChanged(string.Empty);
    }

    public override string ToString() => Loc.Format("Processes_RowAccessibleName", Name, Pid, ClassificationText);
}
