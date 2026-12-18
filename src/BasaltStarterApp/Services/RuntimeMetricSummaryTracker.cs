namespace BasaltStarterApp.Services;

/// <summary>
/// Retains the last non-empty card snapshot per session key, so a poll tick in which
/// neither endpoint answered (server busy/unreachable) keeps showing the last values
/// instead of blanking the cards. Reset clears all keys (server stopped).
/// </summary>
public sealed class RuntimeMetricSummaryTracker
{
    private readonly Dictionary<string, MetricCardsSnapshot> _last = new(StringComparer.Ordinal);

    public MetricCardsSnapshot Apply(string runtimeKey, MetricCardsSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeKey);

        if (HasContent(snapshot))
        {
            _last[runtimeKey] = snapshot;
            return snapshot;
        }

        return _last.TryGetValue(runtimeKey, out var lastKnown) ? lastKnown : Empty();
    }

    public void Reset() => _last.Clear();

    private static bool HasContent(MetricCardsSnapshot snapshot)
        => !string.IsNullOrEmpty(snapshot.StatsText)
           || !string.IsNullOrEmpty(snapshot.TokensText)
           || !string.IsNullOrEmpty(snapshot.MtpTokensText)
           || !string.IsNullOrEmpty(snapshot.KvCacheText);

    private static MetricCardsSnapshot Empty() => new(
        StatsText: string.Empty,
        TokensText: string.Empty,
        MtpTokensText: string.Empty,
        KvCacheText: string.Empty,
        KvCacheBarValue: 0);
}