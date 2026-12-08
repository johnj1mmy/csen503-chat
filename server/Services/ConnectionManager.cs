using System.Collections.Concurrent;
using ChatServer.Contracts;

namespace ChatServer.Services;

// Who is connected right now, over either protocol. One user can have
// several connections (phone and laptop at the same time).
public class ConnectionManager
{
    private record Connection(string User, string Protocol);

    private readonly ConcurrentDictionary<string, Connection> _connections = new();
    private readonly ConcurrentDictionary<string, byte> _knownUsers = new();

    public void Add(string connectionId, string user, string protocol)
    {
        _connections[connectionId] = new Connection(user, protocol);
        _knownUsers.TryAdd(user, 0);
    }

    public string? Remove(string connectionId) =>
        _connections.TryRemove(connectionId, out var c) ? c.User : null;

    public string? GetUser(string connectionId) =>
        _connections.TryGetValue(connectionId, out var c) ? c.User : null;

    public void AddKnownUser(string user) => _knownUsers.TryAdd(user, 0);

    public int ActiveConnections => _connections.Count;

    public IReadOnlyList<string> OnlineUsers =>
        _connections.Values.Select(c => c.User).Distinct().OrderBy(u => u).ToList();

    public IReadOnlyList<UserPresence> Presence()
    {
        var online = OnlineUsers.ToHashSet();
        return _knownUsers.Keys.OrderBy(u => u).Select(u => new UserPresence(u, online.Contains(u))).ToList();
    }

    public IReadOnlyDictionary<string, int> ConnectionsByProtocol() =>
        _connections.Values.GroupBy(c => c.Protocol).ToDictionary(g => g.Key, g => g.Count());
}
