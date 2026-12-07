using ChatServer.Contracts;
using ChatServer.Services;

namespace ChatServer.Api;

public static class AccountApi
{
    public static void MapAccountApi(this WebApplication app)
    {
        app.MapPost("/api/register", (AuthRequest body, AuthService auth, ConnectionManager connections, ChangeNotifier notifier) =>
        {
            var (token, error) = auth.Register(body.Username, body.Password);
            if (token is null) return Results.BadRequest(new { error });

            var name = UserNames.Normalize(body.Username);
            connections.AddKnownUser(name);
            notifier.PresenceChanged();
            return Results.Ok(new AuthResponse(name, token));
        });

        app.MapPost("/api/login", (AuthRequest body, AuthService auth) =>
        {
            var token = auth.Login(body.Username, body.Password);
            return token is null
                ? Results.Json(new { error = "Wrong username or password." }, statusCode: StatusCodes.Status401Unauthorized)
                : Results.Ok(new AuthResponse(UserNames.Normalize(body.Username), token));
        });

        app.MapGet("/api/me", (HttpContext context, AuthService auth) =>
            auth.UserFrom(context) is { } user ? Results.Ok(new { username = user }) : Results.Unauthorized());
    }
}
