namespace ChatServer.Data.Models;

public class ChatGroup
{
    public string Name { get; set; } = "";
    public List<string> Members { get; set; } = new();
    public string CreatedBy { get; set; } = "";
    public long CreatedAtMs { get; set; }
}
