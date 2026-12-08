namespace ChatServer.Contracts;

public record SendMessageRequest(Guid ClientMessageId, string To, string Body, long SentAtMs);

public record MessageDto(
    long Id,
    Guid ClientMessageId,
    string From,
    string To,
    string Body,
    long SentAtMs,
    long ServerAtMs);

public record SendResult(bool Ok, string? Error, MessageDto? Message, bool Duplicate);

public record UserPresence(string Name, bool Online);

public record GroupDto(string Name, IReadOnlyList<string> Members, string CreatedBy);

public record AuthRequest(string? Username, string? Password);

public record AuthResponse(string Username, string Token);

public record CreateGroupRequest(string? Name, List<string>? Members);
