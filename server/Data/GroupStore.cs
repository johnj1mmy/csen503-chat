using ChatServer.Data.Models;

namespace ChatServer.Data;

// Groups live in dbo.ChatGroups, their members in dbo.GroupMembers.
public class GroupStore
{
    private readonly ChatDatabase _db;
    private readonly object _lock = new();
    private readonly Dictionary<string, ChatGroup> _groups = new();

    public GroupStore(ChatDatabase db)
    {
        _db = db;
        using var connection = db.Open();
        using (var command = db.Command(connection, "SELECT Name, CreatedBy, CreatedAtMs FROM dbo.ChatGroups;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var g = new ChatGroup { Name = reader.GetString(0), CreatedBy = reader.GetString(1), CreatedAtMs = reader.GetInt64(2) };
                _groups[g.Name] = g;
            }
        }
        using (var command = db.Command(connection, "SELECT GroupName, Username FROM dbo.GroupMembers ORDER BY GroupName, Position;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                if (_groups.TryGetValue(reader.GetString(0), out var g)) g.Members.Add(reader.GetString(1));
        }
    }

    public bool TryAdd(ChatGroup group)
    {
        lock (_lock)
        {
            if (_groups.ContainsKey(group.Name)) return false;

            // The group and all its members go in together, or not at all.
            using var connection = _db.Open();
            using var transaction = connection.BeginTransaction();
            using (var command = _db.Command(connection,
                "INSERT INTO dbo.ChatGroups (Name, CreatedBy, CreatedAtMs) VALUES (@name, @by, @at);",
                ("@name", group.Name), ("@by", group.CreatedBy), ("@at", group.CreatedAtMs)))
            {
                command.Transaction = transaction;
                command.ExecuteNonQuery();
            }
            for (var i = 0; i < group.Members.Count; i++)
            {
                using var command = _db.Command(connection,
                    "INSERT INTO dbo.GroupMembers (GroupName, Username, Position) VALUES (@name, @user, @pos);",
                    ("@name", group.Name), ("@user", group.Members[i]), ("@pos", i));
                command.Transaction = transaction;
                command.ExecuteNonQuery();
            }
            transaction.Commit();

            _groups[group.Name] = group;
            return true;
        }
    }

    public ChatGroup? Find(string name)
    {
        lock (_lock) return _groups.GetValueOrDefault(name);
    }

    public List<ChatGroup> GroupsOf(string user)
    {
        lock (_lock) return _groups.Values.Where(g => g.Members.Contains(user)).OrderBy(g => g.Name).ToList();
    }
}
