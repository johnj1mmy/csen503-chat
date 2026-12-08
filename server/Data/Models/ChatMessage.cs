namespace ChatServer.Data.Models;

public class ChatMessage
{
    public long Id { get; set; }

    public Guid ClientMessageId { get; set; }

    public string Sender { get; set; } = "";
    public string Recipient { get; set; } = "";
    public string Body { get; set; } = "";
    public long ClientSentAtMs { get; set; }
    public long ServerReceivedAtMs { get; set; }
}
