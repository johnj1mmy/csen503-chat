using ChatServer.Contracts;
using ChatServer.Data;
using ChatServer.Data.Models;

namespace ChatServer.Services;

public class GroupService
{
    public const int MinMembers = 3;

    private readonly GroupStore _groups;
    private readonly UserStore _users;

    public GroupService(GroupStore groups, UserStore users)
    {
        _groups = groups;
        _users = users;
    }

    public (ChatGroup? Group, string? Error) Create(string creator, string? name, IEnumerable<string>? members)
    {
        var groupName = UserNames.Normalize(name);
        if (!UserNames.IsValid(groupName))
            return (null, "Group names can be 1–32 letters or numbers, plus _ . and -");

        var memberList = (members ?? Enumerable.Empty<string>())
            .Select(UserNames.Normalize)
            .Where(m => m.Length > 0)
            .Append(creator)
            .Distinct()
            .ToList();

        var unknown = memberList.FirstOrDefault(m => !_users.Exists(m));
        if (unknown is not null)
            return (null, $"There's no account called \"{unknown}\".");
        if (memberList.Count < MinMembers)
            return (null, $"A group needs at least {MinMembers} people, including you.");

        var group = new ChatGroup
        {
            Name = groupName,
            Members = memberList,
            CreatedBy = creator,
            CreatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        return _groups.TryAdd(group) ? (group, null) : (null, "A group with that name already exists.");
    }

    public ChatGroup? Find(string name) => _groups.Find(name);

    public List<GroupDto> GroupsOf(string user) =>
        _groups.GroupsOf(user).Select(g => new GroupDto(g.Name, g.Members, g.CreatedBy)).ToList();

    public HashSet<string> GroupKeysOf(string user) =>
        _groups.GroupsOf(user).Select(g => UserNames.GroupKey(g.Name)).ToHashSet();
}
