using ChatServer.Data.Models;

namespace ChatServer.Data;

// Messages live in dbo.Messages. A copy is kept in memory so the long polls
// (many per second) don't each hit the database.
public class MessageStore
{
    private readonly ChatDatabase _db;
    private readonly object _lock = new();
    private readonly List<ChatMessage> _messages = new();
    private readonly Dictionary<Guid, ChatMessage> _byClientId = new();
    private long _lastId;

    public MessageStore(ChatDatabase db)
    {
        _db = db;
        using var connection = db.Open();
        using var command = db.Command(connection, """
            SELECT Id, ClientMessageId, Sender, Recipient, Body, ClientSentAtMs, ServerReceivedAtMs
            FROM dbo.Messages
            ORDER BY Id;
            """);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var m = new ChatMessage
            {
                Id = reader.GetInt64(0),
                ClientMessageId = reader.GetGuid(1),
                Sender = reader.GetString(2),
                Recipient = reader.GetString(3),
                Body = reader.GetString(4),
                ClientSentAtMs = reader.GetInt64(5),
                ServerReceivedAtMs = reader.GetInt64(6)
            };
            _messages.Add(m);
            _byClientId[m.ClientMessageId] = m;
            _lastId = Math.Max(_lastId, m.Id);
        }
    }

    public long LastId
    {
        get { lock (_lock) return _lastId; }
    }

    public (ChatMessage Message, bool IsNew) AddIfNew(ChatMessage candidate)
    {
        lock (_lock)
        {
            if (_byClientId.TryGetValue(candidate.ClientMessageId, out var existing))
                return (existing, false);

            candidate.Id = _lastId + 1;

            // Saved in the database before the sender gets its ack, so a restart can't lose it.
            using var connection = _db.Open();
            using var command = _db.Command(connection, """
                INSERT INTO dbo.Messages (Id, ClientMessageId, Sender, Recipient, Body, ClientSentAtMs, ServerReceivedAtMs)
                VALUES (@id, @cid, @from, @to, @body, @sent, @received);
                """,
                ("@id", candidate.Id), ("@cid", candidate.ClientMessageId), ("@from", candidate.Sender),
                ("@to", candidate.Recipient), ("@body", candidate.Body),
                ("@sent", candidate.ClientSentAtMs), ("@received", candidate.ServerReceivedAtMs));
            command.ExecuteNonQuery();

            _lastId = candidate.Id;
            _messages.Add(candidate);
            _byClientId[candidate.ClientMessageId] = candidate;
            return (candidate, true);
        }
    }

    public List<ChatMessage> GetSince(string user, long afterId, IReadOnlySet<string> groupKeys)
    {
        lock (_lock)
        {
            return _messages
                .Where(m => m.Id > afterId &&
                            (m.Sender == user || m.Recipient == user || groupKeys.Contains(m.Recipient)))
                .ToList();
        }
    }

    public List<string> KnownUsers()
    {
        lock (_lock)
        {
            return _messages
                .SelectMany(m => new[] { m.Sender, m.Recipient })
                .Where(name => !name.StartsWith("group:"))
                .Distinct()
                .ToList();
        }
    }
}
