namespace ChatServer.Data.Models;

public class ChatMessage
{
    // Assigned by the server, goes up by one for every message. Phones use it to ask
    // for "everything after #N" when they reconnect.
    public long Id { get; set; }

    // Picked by the phone. A resent message keeps the same value, so we can spot duplicates.
    public Guid ClientMessageId { get; set; }

    public string Sender { get; set; } = "";
    public string Recipient { get; set; } = "";   // a username, or "group:<name>"
    public string Body { get; set; } = "";
    public long ClientSentAtMs { get; set; }
    public long ServerReceivedAtMs { get; set; }
}
