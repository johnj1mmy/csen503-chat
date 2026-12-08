using System.Collections.Concurrent;

namespace ChatServer.Services;

public record MetricsSnapshot(
    int ActiveConnections,
    IReadOnlyList<string> OnlineUsers,
    IReadOnlyDictionary<string, int> ConnectionsByProtocol,
    double MessagesPerSecond,
    double BytesPerSecond,
    long TotalMessages,
    long TotalBytes,
    long TotalConnects,
    long TotalDisconnects,
    double AvgRoundTripMs,
    long UptimeSeconds,
    IReadOnlyList<MessageFlow> RecentFlows,
    IReadOnlyList<int> MessagesPerSecondHistory,
    double PeakMessagesPerSecond,
    IReadOnlyList<SenderCount> TopSenders);

public record SenderCount(string User, long Messages);

public record MessageFlow(string From, string To);

public class MetricsService
{
    private const int RateWindowSeconds = 5;
    private const int RttWindowSeconds = 30;
    private const int HistorySeconds = 60;
    private const int TopSenderCount = 5;

    private readonly ConnectionManager _connections;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly ConcurrentQueue<(long AtMs, int Bytes)> _recent = new();
    private readonly ConcurrentQueue<(long AtMs, double Ms)> _roundTrips = new();
    private readonly ConcurrentQueue<MessageFlow> _flows = new();

    private readonly ConcurrentDictionary<long, int> _perSecond = new();
    private readonly ConcurrentDictionary<string, long> _sentBy = new();
    private double _peakRate;

    private long _totalMessages, _totalBytes, _totalConnects, _totalDisconnects;

    public MetricsService(ConnectionManager connections) => _connections = connections;

    public void RecordConnect() => Interlocked.Increment(ref _totalConnects);
    public void RecordDisconnect() => Interlocked.Increment(ref _totalDisconnects);

    public void RecordMessage(int bytes, string from, IEnumerable<string> recipients)
    {
        Interlocked.Increment(ref _totalMessages);
        Interlocked.Add(ref _totalBytes, bytes);
        _recent.Enqueue((Now(), bytes));
        _perSecond.AddOrUpdate(Now() / 1000, 1, (_, n) => n + 1);
        _sentBy.AddOrUpdate(from, 1, (_, n) => n + 1);

        foreach (var to in recipients.Where(r => r != from))
            if (_flows.Count < 200) _flows.Enqueue(new MessageFlow(from, to));
    }

    // Measured on the phone (send -> ack), so clock differences between devices don't matter.
    public void RecordRoundTrip(double ms)
    {
        if (ms is < 0 or > 60_000) return;
        _roundTrips.Enqueue((Now(), ms));
    }

    public MetricsSnapshot Snapshot()
    {
        var now = Now();
        while (_recent.TryPeek(out var r) && r.AtMs < now - RateWindowSeconds * 1000) _recent.TryDequeue(out _);
        while (_roundTrips.TryPeek(out var t) && t.AtMs < now - RttWindowSeconds * 1000) _roundTrips.TryDequeue(out _);

        var window = _recent.ToArray();
        var rtts = _roundTrips.ToArray();
        var flows = new List<MessageFlow>();
        while (_flows.TryDequeue(out var f)) flows.Add(f);

        var rate = Math.Round(window.Length / (double)RateWindowSeconds, 2);
        if (rate > _peakRate) _peakRate = rate;

        return new MetricsSnapshot(
            ActiveConnections: _connections.ActiveConnections,
            OnlineUsers: _connections.OnlineUsers,
            ConnectionsByProtocol: _connections.ConnectionsByProtocol(),
            MessagesPerSecond: rate,
            BytesPerSecond: Math.Round(window.Sum(w => w.Bytes) / (double)RateWindowSeconds, 1),
            TotalMessages: Interlocked.Read(ref _totalMessages),
            TotalBytes: Interlocked.Read(ref _totalBytes),
            TotalConnects: Interlocked.Read(ref _totalConnects),
            TotalDisconnects: Interlocked.Read(ref _totalDisconnects),
            AvgRoundTripMs: rtts.Length == 0 ? 0 : Math.Round(rtts.Average(r => r.Ms), 1),
            UptimeSeconds: (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds,
            RecentFlows: flows,
            MessagesPerSecondHistory: History(now),
            PeakMessagesPerSecond: _peakRate,
            TopSenders: _sentBy
                .OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
                .Take(TopSenderCount)
                .Select(kv => new SenderCount(kv.Key, kv.Value))
                .ToList());
    }

    private List<int> History(long nowMs)
    {
        var current = nowMs / 1000;
        foreach (var second in _perSecond.Keys)
            if (second <= current - HistorySeconds) _perSecond.TryRemove(second, out _);

        var history = new List<int>(HistorySeconds);
        for (var s = current - HistorySeconds + 1; s <= current; s++)
            history.Add(_perSecond.GetValueOrDefault(s));
        return history;
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
