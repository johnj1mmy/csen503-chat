namespace ChatServer.Data.Models;

public class UserAccount
{
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Salt { get; set; } = "";
    public long CreatedAtMs { get; set; }
}
