using System.Text.RegularExpressions;

namespace ChatServer.Services;

public static partial class UserNames
{
    public const string GroupPrefix = "group:";

    public static string Normalize(string? name) => (name ?? "").Trim().ToLowerInvariant();

    public static bool IsValid(string name) => ValidName().IsMatch(name);

    public static bool IsGroupKey(string to) => to.StartsWith(GroupPrefix, StringComparison.Ordinal);

    public static string GroupKey(string groupName) => GroupPrefix + groupName;

    [GeneratedRegex(@"^[\p{L}\p{N}_.\-]{1,32}$")]
    private static partial Regex ValidName();
}
