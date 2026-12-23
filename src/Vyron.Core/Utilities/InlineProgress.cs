namespace Vyron.Core.Utilities;

/// <summary>
/// Forwards each report immediately on the reporting thread. Use it to adapt one progress type to another
/// inside a service: <see cref="Progress{T}"/> posts to the thread pool when there is no UI context, so its
/// callbacks can arrive out of order or after the operation has already reported completion.
/// </summary>
public sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
