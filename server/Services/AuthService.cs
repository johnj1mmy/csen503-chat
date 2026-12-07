using System.Security.Cryptography;
using System.Text;
using ChatServer.Data;
using ChatServer.Data.Models;

namespace ChatServer.Services;

public class AuthService
{
    private const int HashIterations = 100_000;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromDays(30);

    private readonly UserStore _users;
    private readonly byte[] _signingKey;

    public AuthService(UserStore users, string keyPath)
    {
        _users = users;
        _signingKey = LoadOrCreateKey(keyPath);
    }

    public (string? Token, string? Error) Register(string? username, string? password)
    {
        var name = UserNames.Normalize(username);
        password ??= "";

        if (!UserNames.IsValid(name))
            return (null, "Usernames can be 1–32 letters or numbers, plus _ . and -");
        if (password.Length < 6)
            return (null, "Your password needs at least 6 characters.");

        var salt = RandomNumberGenerator.GetBytes(16);
        var account = new UserAccount
        {
            Username = name,
            Salt = Convert.ToBase64String(salt),
            PasswordHash = Convert.ToBase64String(HashPassword(password, salt)),
            CreatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };

        if (!_users.TryAdd(account))
            return (null, "That username is already taken.");

        return (IssueToken(name), null);
    }

    public string? Login(string? username, string? password)
    {
        var account = _users.Find(UserNames.Normalize(username));
        if (account is null) return null;

        var expected = Convert.FromBase64String(account.PasswordHash);
        var actual = HashPassword(password ?? "", Convert.FromBase64String(account.Salt));
        return CryptographicOperations.FixedTimeEquals(expected, actual) ? IssueToken(account.Username) : null;
    }

    public string? UserFrom(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? ValidateToken(header["Bearer ".Length..])
            : null;
    }

    // Token = base64(username|expiry) + "." + HMAC signature. No session table needed,
    // and tokens still work after a server restart because the key is saved to disk.
    public string? ValidateToken(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var parts = token.Split('.');
        if (parts.Length != 2) return null;

        byte[] givenSignature;
        try { givenSignature = FromBase64Url(parts[1]); }
        catch (FormatException) { return null; }

        var expectedSignature = HMACSHA256.HashData(_signingKey, Encoding.UTF8.GetBytes(parts[0]));
        if (!CryptographicOperations.FixedTimeEquals(givenSignature, expectedSignature)) return null;

        var payload = Encoding.UTF8.GetString(FromBase64Url(parts[0]));
        var separator = payload.LastIndexOf('|');
        if (separator < 0 || !long.TryParse(payload[(separator + 1)..], out var expires)) return null;
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expires) return null;

        var user = payload[..separator];
        return _users.Exists(user) ? user : null;
    }

    private string IssueToken(string username)
    {
        var expires = DateTimeOffset.UtcNow.Add(TokenLifetime).ToUnixTimeSeconds();
        var payload = ToBase64Url(Encoding.UTF8.GetBytes($"{username}|{expires}"));
        var signature = ToBase64Url(HMACSHA256.HashData(_signingKey, Encoding.UTF8.GetBytes(payload)));
        return $"{payload}.{signature}";
    }

    // PBKDF2 with a random salt per user: the plain password is never stored.
    private static byte[] HashPassword(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, HashIterations, HashAlgorithmName.SHA256, 32);

    private static byte[] LoadOrCreateKey(string path)
    {
        if (File.Exists(path)) return File.ReadAllBytes(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, key);
        return key;
    }

    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
