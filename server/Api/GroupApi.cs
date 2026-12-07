using ChatServer.Contracts;
using ChatServer.Services;

namespace ChatServer.Api;

public static class GroupApi
{
    public static void MapGroupApi(this WebApplication app)
    {
        app.MapGet("/api/groups", (HttpContext context, AuthService auth, GroupService groups) =>
            auth.UserFrom(context) is { } user ? Results.Ok(groups.GroupsOf(user)) : Results.Unauthorized());

        app.MapPost("/api/groups", (HttpContext context, CreateGroupRequest body,
                                    AuthService auth, GroupService groups, ChangeNotifier notifier) =>
        {
            var user = auth.UserFrom(context);
            if (user is null) return Results.Unauthorized();

            var (group, error) = groups.Create(user, body.Name, body.Members);
            if (group is null) return Results.BadRequest(new { error });

            notifier.GroupsChanged();
            return Results.Ok(new GroupDto(group.Name, group.Members, group.CreatedBy));
        });
    }
}
