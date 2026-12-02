using System.Collections.Concurrent;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class WatcherService : IDisposable
{
    private readonly PingService _pingService;
    private readonly StorageService _storage;
    private readonly object _lock = new();
    private readonly List<WatcherTarget> _targets;
    private readonly List<WatcherEventLog> _eventLogs = [];
    private readonly ConcurrentDictionary<string, DateTime> _nextRunUtc = new();
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public bool IsRunning { get; private set; }

    public event Action<WatcherTarget>? TargetUpdated;
    public event Action<WatcherEventLog>? StateChanged;

    public WatcherService(PingService pingService, StorageService storage)
    {
        _pingService = pingService;
        _storage = storage;
        _targets = _storage.LoadWatchers();
    }

    public IReadOnlyList<WatcherTarget> GetTargets()
    {
        lock (_lock) return _targets.ToList();
    }

    public IReadOnlyList<WatcherEventLog> GetEventLogs()
    {
        lock (_lock) return _eventLogs.ToList();
    }

    public void AddOrUpdateTarget(WatcherTarget target)
    {
        lock (_lock)
        {
            var idx = _targets.FindIndex(t => t.Id == target.Id);
            if (idx >= 0)
            {
                // Preserve live runtime stats when editing config
                var existing = _targets[idx];
                target.State = existing.State;
                target.LastLatencyMs = existing.LastLatencyMs;
                target.LastMessage = existing.LastMessage;
                target.LastCheckedAt = existing.LastCheckedAt;
                target.LastStateChangedAt = existing.LastStateChangedAt;
                target.TotalChecks = existing.TotalChecks;
                target.SuccessfulChecks = existing.SuccessfulChecks;
                target.RecentHistory = existing.RecentHistory;
                _targets[idx] = target;
            }
            else
            {
                _targets.Add(target);
            }
            _nextRunUtc[target.Id] = DateTime.UtcNow;
            _storage.SaveWatchers(_targets);
        }
        TargetUpdated?.Invoke(target);
    }

    public void RemoveTarget(string id)
    {
        lock (_lock)
        {
            _targets.RemoveAll(t => t.Id == id);
            _nextRunUtc.TryRemove(id, out _);
            _storage.SaveWatchers(_targets);
        }
    }

    public void ClearEventLogs()
    {
        lock (_lock) _eventLogs.Clear();
    }

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        _loopCts = new CancellationTokenSource();
        foreach (var t in GetTargets())
            _nextRunUtc[t.Id] = DateTime.UtcNow;

        _loopTask = Task.Run(() => MonitorLoopAsync(_loopCts.Token));
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _loopCts = null;
    }

    public async Task CheckAllNowAsync(CancellationToken ct = default)
    {
        var list = GetTargets().Where(t => t.IsEnabled).ToList();
        await Task.WhenAll(list.Select(t => CheckTargetAsync(t, ct)));
    }

    public async Task CheckTargetAsync(WatcherTarget target, CancellationToken ct = default)
    {
        PingReplyEntry reply;
        try
        {
            reply = target.CheckType switch
            {
                WatcherCheckType.Tcp => await _pingService.PingTcpOnceAsync(target.Host, target.Port, target.TimeoutMs, 1, ct),
                WatcherCheckType.Http => await _pingService.PingHttpOnceAsync(target.Host, target.TimeoutMs, useGet: false, 1, ct),
                _ => await _pingService.PingIcmpOnceAsync(target.Host, target.TimeoutMs, ct: ct)
            };
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            reply = new PingReplyEntry { Success = false, StatusText = ex.Message };
        }

        bool isOnline = target.CheckType == WatcherCheckType.Http && target.ExpectedHttpStatus > 0
            ? reply.HttpStatusCode == target.ExpectedHttpStatus
            : reply.Success;

        var newState = isOnline ? WatcherState.Online : WatcherState.Offline;
        WatcherEventLog? transition = null;

        lock (_lock)
        {
            var prevState = target.State;
            target.TotalChecks++;
            if (isOnline) target.SuccessfulChecks++;
            target.LastLatencyMs = reply.RoundtripMs;
            target.LastMessage = reply.StatusText;
            target.LastCheckedAt = DateTime.Now;
            target.RecentHistory.Add(isOnline);
            if (target.RecentHistory.Count > 30)
                target.RecentHistory.RemoveAt(0);

            if (prevState != newState)
            {
                target.State = newState;
                target.LastStateChangedAt = DateTime.Now;

                if (prevState != WatcherState.Unknown)
                {
                    transition = new WatcherEventLog
                    {
                        Timestamp = DateTime.Now,
                        TargetId = target.Id,
                        TargetName = string.IsNullOrWhiteSpace(target.Name) ? target.Host : target.Name,
                        Host = target.Host,
                        PreviousState = prevState,
                        NewState = newState,
                        Details = isOnline
                            ? $"Recovered ({reply.RoundtripMs:F1} ms - {reply.StatusText})"
                            : $"Unreachable ({reply.StatusText})"
                    };
                    _eventLogs.Insert(0, transition);
                    if (_eventLogs.Count > 250)
                        _eventLogs.RemoveRange(250, _eventLogs.Count - 250);
                }
            }
        }

        _nextRunUtc[target.Id] = DateTime.UtcNow.AddSeconds(Math.Max(3, target.IntervalSeconds));
        TargetUpdated?.Invoke(target);
        if (transition is not null)
            StateChanged?.Invoke(transition);
    }

    private async Task MonitorLoopAsync(CancellationToken ct)
    {
        var inFlight = new ConcurrentDictionary<string, byte>();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.UtcNow;
                var due = GetTargets()
                    .Where(t => t.IsEnabled &&
                                (!_nextRunUtc.TryGetValue(t.Id, out var next) || next <= now) &&
                                !inFlight.ContainsKey(t.Id))
                    .ToList();

                foreach (var target in due)
                {
                    if (inFlight.TryAdd(target.Id, 0))
                    {
                        _ = Task.Run(async () =>
                        {
                            try { await CheckTargetAsync(target, ct); }
                            finally { inFlight.TryRemove(target.Id, out _); }
                        }, ct);
                    }
                }

                await Task.Delay(1000, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(1500, ct);
            }
        }
    }

    public void Dispose() => Stop();
}
