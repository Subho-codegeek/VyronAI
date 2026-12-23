using Vyron.Core.Abstractions;
using Vyron.Core.Models;

namespace Vyron.Core.Services;

public sealed class SystemStateStore : ISystemStateStore
{
    private volatile AnalysisResult? _analysis;
    private volatile IReadOnlyList<StartupEntry>? _startup;

    public event EventHandler? AnalysisUpdated;

    public AnalysisResult? LatestAnalysis => _analysis;

    public IReadOnlyList<StartupEntry>? LatestStartupEntries => _startup;

    public void SetAnalysis(AnalysisResult result)
    {
        _analysis = result;
        AnalysisUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void SetStartupEntries(IReadOnlyList<StartupEntry> entries) => _startup = entries;
}
