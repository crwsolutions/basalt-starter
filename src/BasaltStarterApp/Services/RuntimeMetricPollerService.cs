using BasaltStarterApp.Models;

namespace BasaltStarterApp.Services;

/// <summary>Cards snapshot the poller sends to the UI (marshaled to the main thread).</summary>
/// (Hardware is not part of this snapshot: the Hardware card polls the machine-wide
/// nvidia-smi listing on its own, independent of a loaded model.)
public sealed record MetricCardsSnapshot(
    string StatsText,
    string TokensText,
    string MtpTokensText,
    string KvCacheText,
    double KvCacheBarValue);

public sealed class MetricCardsUpdatedEventArgs : EventArgs
{
    public MetricCardsUpdatedEventArgs(MetricCardsSnapshot snapshot) => Snapshot = snapshot;
    public MetricCardsSnapshot Snapshot { get; }
}

/// <summary>
/// Polls /slots and /metrics (both always present in Basalt) of the current server
/// per tick (ServerHealthService pattern: StateChanged → start/stop, 2 s tick, 2 s timeout).
/// An unreachable endpoint = empty text; the summary tracker retains the last-known values.
/// </summary>
public sealed class RuntimeMetricPollerService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly BasaltProcessService _processService;
    private readonly RuntimeMetricSummaryTracker _summaryTracker;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly SemaphoreSlim _pollLock = new(1, 1);

    private CancellationTokenSource? _cts;

    /// <summary>Card data for the Overview cards (on the thread where MetricsUpdated fires).</summary>
    public event EventHandler<MetricCardsUpdatedEventArgs>? MetricsUpdated;

    public RuntimeMetricPollerService(
        BasaltProcessService processService,
        RuntimeMetricSummaryTracker summaryTracker)
    {
        _processService = processService;
        _summaryTracker = summaryTracker;
        _processService.StateChanged += OnProcessStateChanged;
    }

    private void OnProcessStateChanged(object? sender, ServerStateChangedEventArgs e)
    {
        if (e.State is BasaltServerState.Starting or BasaltServerState.Running)
        {
            StartPolling();
        }
        else
        {
            StopPolling();
        }
    }

    private void StartPolling()
    {
        if (!_pollLock.Wait(0))
        {
            return;
        }

        try
        {
            if (_cts is not null)
            {
                return; // already polling
            }

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => PollLoopAsync(token), token);
        }
        finally
        {
            _pollLock.Release();
        }
    }

    private void StopPolling()
    {
        if (!_pollLock.Wait(0))
        {
            return;
        }

        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            _summaryTracker.Reset();
            RaiseUpdated(new MetricCardsSnapshot(
                StatsText: string.Empty,
                TokensText: string.Empty,
                MtpTokensText: string.Empty,
                KvCacheText: string.Empty,
                KvCacheBarValue: 0));
        }
        finally
        {
            _pollLock.Release();
        }
    }

    private async Task PollLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var session = _processService.Session;
            var state = _processService.State;
            if (session is null || state is not (BasaltServerState.Starting or BasaltServerState.Running))
            {
                break;
            }

            await TickAsync(session, token);

            try
            {
                await Task.Delay(PollInterval, token);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    private async Task TickAsync(LoadedSession session, CancellationToken token)
    {
        BasaltMetricsSnapshot? metrics = null;
        RuntimeSlotSnapshot? slot = null;

        try
        {
            var raw = await _httpClient.GetStringAsync($"http://127.0.0.1:{session.Port}/metrics", token);
            metrics = RuntimeMetrics.Parse(raw);
        }
        catch
        {
            // server not reachable yet → last-known retention only
        }

        try
        {
            var raw = await _httpClient.GetStringAsync($"http://127.0.0.1:{session.Port}/slots", token);
            slot = RuntimeDashboardService.ParseSlotSnapshot(raw);
        }
        catch
        {
            // server not reachable yet → last-known retention only
        }

        // The Hardware card is polled separately by the Overview VM (nvidia-smi is
        // independent of a loaded model).
        var summary = _summaryTracker.Apply(
            $"{session.Model.ModelId}|{session.Port}",
            new MetricCardsSnapshot(
                StatsText: slot is not null ? RuntimeDashboardService.StatsLabel(slot) : string.Empty,
                TokensText: metrics is not null ? RuntimeDashboardService.TokensLabel(metrics) : string.Empty,
                MtpTokensText: RuntimeDashboardService.MtpLabel(slot, metrics),
                KvCacheText: metrics is not null ? RuntimeDashboardService.KvLabel(metrics) : string.Empty,
                // 0..1 fraction for the KV cache ProgressBar (0 = unknown/empty, same convention as the Hardware bars).
                KvCacheBarValue: RuntimeDashboardService.KvCacheUsagePercent(metrics) is double percent
                    ? Math.Clamp(percent / 100.0, 0, 1)
                    : 0));

        RaiseUpdated(new MetricCardsSnapshot(
            StatsText: summary.StatsText,
            TokensText: summary.TokensText,
            MtpTokensText: summary.MtpTokensText,
            KvCacheText: summary.KvCacheText,
            KvCacheBarValue: summary.KvCacheBarValue));
    }

    private void RaiseUpdated(MetricCardsSnapshot snapshot) =>
        MetricsUpdated?.Invoke(this, new MetricCardsUpdatedEventArgs(snapshot));
}