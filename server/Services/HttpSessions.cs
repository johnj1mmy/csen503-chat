using System.Collections.Concurrent;

namespace ChatServer.Services;

// HTTP has no lasting connection, so a "connected phone" is a session that keeps polling.
// Each open page picks a random session id and sends it with every request.
public class HttpSessions
{
    private class Session
    {
        public string User = "";
        public long LastSeenMs;
        public int OpenPolls;
    }

    // a phone that hasn't polled for this long (airplane mode, tab killed) counts as gone
    public const int TimeoutMs = 5000;

    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private readonly ConnectionManager _connections;
    private readonly MetricsService _metrics;
    private readonly ChangeNotifier _notifier;
    private readonly ILogger<HttpSessions> _log;

    public HttpSessions(ConnectionManager connections, MetricsService metrics, ChangeNotifier notifier, ILogger<HttpSessions> log)
    {
        _connections = connections;
        _metrics = metrics;
        _notifier = notifier;
        _log = log;
    }

    public void Seen(string sessionId, string user, string protocol)
    {
        if (_sessions.TryGetValue(sessionId, out var existing))
        {
            existing.LastSeenMs = Now();
            return;
        }

        if (!_sessions.TryAdd(sessionId, new Session { User = user, LastSeenMs = Now() }))
            return;

        _connections.Add(sessionId, user, protocol);
        _metrics.RecordConnect();
        _log.LogInformation("[{Protocol}] {User} connected ({Count} active)", protocol, user, _connections.ActiveConnections);
        _notifier.PresenceChanged();
    }

    public void PollStarted(string sessionId)
    {
        if (_sessions.TryGetValue(sessionId, out var s)) Interlocked.Increment(ref s.OpenPolls);
    }

    public void PollEnded(string sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var s)) return;
        Interlocked.Decrement(ref s.OpenPolls);
        s.LastSeenMs = Now();
    }

    public void End(string sessionId)
    {
        if (!_sessions.TryRemove(sessionId, out var s)) return;
        _connections.Remove(sessionId);
        _metrics.RecordDisconnect();
        _log.LogInformation("{User} disconnected ({Count} active)", s.User, _connections.ActiveConnections);
        _notifier.PresenceChanged();
    }

    public void RemoveSilent()
    {
        var now = Now();
        foreach (var (id, s) in _sessions)
            if (s.OpenPolls <= 0 && now - s.LastSeenMs > TimeoutMs)
                End(id);
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public class SessionSweeper : BackgroundService
{
    private readonly HttpSessions _sessions;

    public SessionSweeper(HttpSessions sessions) => _sessions = sessions;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            _sessions.RemoveSilent();
    }
}
