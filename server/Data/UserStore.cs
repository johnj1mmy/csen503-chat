using ChatServer.Data.Models;

namespace ChatServer.Data;

// Accounts live in dbo.Users. They're also kept in memory so login checks are instant.
public class UserStore
{
    private readonly ChatDatabase _db;
    private readonly object _lock = new();
    private readonly Dictionary<string, UserAccount> _users = new();

    public UserStore(ChatDatabase db)
    {
        _db = db;
        using var connection = db.Open();
        using var command = db.Command(connection, "SELECT Username, PasswordHash, Salt, CreatedAtMs FROM dbo.Users;");
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var u = new UserAccount
            {
                Username = reader.GetString(0),
                PasswordHash = reader.GetString(1),
                Salt = reader.GetString(2),
                CreatedAtMs = reader.GetInt64(3)
            };
            _users[u.Username] = u;
        }
    }

    public bool TryAdd(UserAccount account)
    {
        lock (_lock)
        {
            if (_users.ContainsKey(account.Username)) return false;

            using var connection = _db.Open();
            using var command = _db.Command(connection,
                "INSERT INTO dbo.Users (Username, PasswordHash, Salt, CreatedAtMs) VALUES (@u, @h, @s, @t);",
                ("@u", account.Username), ("@h", account.PasswordHash), ("@s", account.Salt), ("@t", account.CreatedAtMs));
            command.ExecuteNonQuery();

            _users[account.Username] = account;
            return true;
        }
    }

    public UserAccount? Find(string username)
    {
        lock (_lock) return _users.GetValueOrDefault(username);
    }

    public bool Exists(string username) => Find(username) is not null;

    public List<string> AllUsernames()
    {
        lock (_lock) return _users.Keys.ToList();
    }
}
