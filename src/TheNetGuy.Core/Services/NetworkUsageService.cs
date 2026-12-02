using System.Net.NetworkInformation;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class NetworkUsageService
{
    private readonly StorageService _storage;
    private readonly Dictionary<string, (long Rx, long Tx, DateTime Time)> _previous = new();
    private long _lastAggregateRx;
    private long _lastAggregateTx;
    private bool _aggregateInitialized;

    public NetworkUsageService(StorageService storage) => _storage = storage;

    public List<InterfaceUsageSnapshot> SampleInterfaces()
    {
        var now = DateTime.UtcNow;
        var list = new List<InterfaceUsageSnapshot>();
        long aggRx = 0, aggTx = 0;

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            try
            {
                var stats = ni.GetIPStatistics();
                long rx = stats.BytesReceived;
                long tx = stats.BytesSent;
                double rxBps = 0, txBps = 0;

                if (_previous.TryGetValue(ni.Id, out var prev))
                {
                    double dt = (now - prev.Time).TotalSeconds;
                    if (dt > 0.1)
                    {
                        rxBps = Math.Max(0, (rx - prev.Rx) / dt);
                        txBps = Math.Max(0, (tx - prev.Tx) / dt);
                    }
                }
                _previous[ni.Id] = (rx, tx, now);

                if (ni.OperationalStatus == OperationalStatus.Up)
                {
                    aggRx += rx;
                    aggTx += tx;
                }

                list.Add(new InterfaceUsageSnapshot
                {
                    InterfaceId = ni.Id,
                    InterfaceName = ni.Name,
                    InterfaceType = ni.NetworkInterfaceType.ToString(),
                    IsUp = ni.OperationalStatus == OperationalStatus.Up,
                    BytesReceived = rx,
                    BytesSent = tx,
                    DownloadBps = rxBps,
                    UploadBps = txBps,
                    PacketsReceived = stats.UnicastPacketsReceived,
                    PacketsSent = stats.UnicastPacketsSent,
                    ErrorsAndDiscards = stats.IncomingPacketsWithErrors + stats.OutgoingPacketsWithErrors +
                                        stats.IncomingPacketsDiscarded + stats.OutgoingPacketsDiscarded
                });
            }
            catch { }
        }

        // Accumulate daily usage delta
        if (_aggregateInitialized)
        {
            long dRx = Math.Max(0, aggRx - _lastAggregateRx);
            long dTx = Math.Max(0, aggTx - _lastAggregateTx);
            if (dRx > 0 || dTx > 0)
                RecordDailyDelta(dRx, dTx);
        }
        _lastAggregateRx = aggRx;
        _lastAggregateTx = aggTx;
        _aggregateInitialized = true;

        return list.OrderByDescending(x => x.IsUp).ThenByDescending(x => x.TotalBytes).ToList();
    }

    public List<DailyUsageRecord> GetDailyHistory() => _storage.LoadUsageHistory();

    public void ResetDailyHistory() => _storage.SaveUsageHistory([]);

    private void RecordDailyDelta(long deltaRx, long deltaTx)
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var records = _storage.LoadUsageHistory();
        var rec = records.FirstOrDefault(r => r.DateKey == today);
        if (rec is null)
        {
            rec = new DailyUsageRecord { DateKey = today };
            records.Insert(0, rec);
            if (records.Count > 90) records.RemoveRange(90, records.Count - 90);
        }
        rec.BytesReceived += deltaRx;
        rec.BytesSent += deltaTx;
        _storage.SaveUsageHistory(records);
    }
}
