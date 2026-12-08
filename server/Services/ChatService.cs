using ChatServer.Contracts;
using ChatServer.Data;
using ChatServer.Data.Models;

namespace ChatServer.Services;

// The chat rules: storing, de-duplicating and syncing messages.
public class ChatService
{
    public const int MaxBodyLength = 4000;

    private readonly MessageStore _store;
    private readonly UserStore _users;
    private readonly GroupService _groups;

    public ChatService(MessageStore store, UserStore users, GroupService groups)
    {
        _store = store;
        _users = users;
        _groups = groups;
    }

    public (MessageDto Message, bool IsNew, IReadOnlyList<string> Recipients) Save(string from, SendMessageRequest request)
    {
        if (request.ClientMessageId == Guid.Empty) throw new ArgumentException("Missing message id.");
        if (string.IsNullOrEmpty(request.Body)) throw new ArgumentException("Empty message.");
        if (request.Body.Length > MaxBodyLength) throw new ArgumentException($"Messages can be at most {MaxBodyLength} characters.");

        var to = (request.To ?? "").Trim();
        List<string> recipients;

        if (UserNames.IsGroupKey(to))
        {
            var group = _groups.Find(UserNames.Normalize(to[UserNames.GroupPrefix.Length..]))
                        ?? throw new ArgumentException("That group doesn't exist.");
            if (!group.Members.Contains(from)) throw new ArgumentException("You're not a member of that group.");
            to = UserNames.GroupKey(group.Name);
            recipients = group.Members;
        }
        else
        {
            to = UserNames.Normalize(to);
            if (!UserNames.IsValid(to) || !_users.Exists(to))
                throw new ArgumentException($"There's no account called \"{to}\".");
            recipients = new List<string> { to, from }.Distinct().ToList();
        }

        var (stored, isNew) = _store.AddIfNew(new ChatMessage
        {
            ClientMessageId = request.ClientMessageId,
            Sender = from,
            Recipient = to,
            Body = request.Body,
            ClientSentAtMs = request.SentAtMs,
            ServerReceivedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });

        return (ToDto(stored), isNew, recipients);
    }

    public List<MessageDto> GetSince(string user, long afterId) =>
        _store.GetSince(user, afterId, _groups.GroupKeysOf(user)).Select(ToDto).ToList();

    public List<string> KnownUsers() => _store.KnownUsers();

    public long LastId => _store.LastId;

    private static MessageDto ToDto(ChatMessage m) =>
        new(m.Id, m.ClientMessageId, m.Sender, m.Recipient, m.Body, m.ClientSentAtMs, m.ServerReceivedAtMs);
}
