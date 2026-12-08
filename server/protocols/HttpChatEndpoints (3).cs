using System.Text;
using ChatServer.Contracts;
using ChatServer.Services;

namespace ChatServer.Protocols.Http;

public record RoundTripReport(double Ms);

// The chat itself, as plain HTTP requests. In HTTPS mode the very same requests
// travel inside TLS.
//
//   POST /api/messages      send one message; the response is the acknowledgement
//   GET  /api/poll          long poll: the server holds the request until there is
//                           something new for this user (or 3 s pass), then answers
//   GET  /api/messages      everything after a given server number (catch-up after offline)
//   POST /api/rtt           the phone reports how long its last send took (for metrics)
//   POST /api/bye           the page is closing, end the session now
public static class HttpChatEndpoints
{
    private static readonly TimeSpan PollWait = TimeSpan.FromSeconds(3);

    public static void MapHttpChat(this WebApplication app)
    {
        app.MapPost("/api/messages", (HttpContext ctx, SendMessageRequest body, AuthService auth, ChatService chat,
                                      HttpSessions sessions, MetricsService metrics, ChangeNotifier notifier) =>
        {
            var user = auth.UserFrom(ctx);
            if (user is null) return Results.Unauthorized();
            TouchSession(ctx, user, sessions);

            try
            {
                var (message, isNew, recipients) = chat.Save(user, body);
                if (isNew)
                {
                    metrics.RecordMessage(Encoding.UTF8.GetByteCount(message.Body), user, recipients);
                    notifier.MessagesChanged();
                }
                // a resent copy still gets an ack, it just isn't delivered twice
                return Results.Ok(new SendResult(true, null, message, !isNew));
            }
            catch (ArgumentException ex)
            {
                return Results.Ok(new SendResult(false, ex.Message, null, false));
            }
        });

        app.MapGet("/api/messages", (HttpContext ctx, long after, AuthService auth, ChatService chat) =>
            auth.UserFrom(ctx) is { } user ? Results.Ok(chat.GetSince(user, after)) : Results.Unauthorized());

        app.MapGet("/api/poll", async (HttpContext ctx, string session, long after, long presence, long groups,
                                       AuthService auth, ChatService chat, HttpSessions sessions,
                                       ChangeNotifier notifier, ConnectionManager connections) =>
        {
            var user = auth.UserFrom(ctx);
            if (user is null) return Results.Unauthorized();

            sessions.Seen(session, user, ctx.Request.IsHttps ? "HTTPS" : "HTTP");
            sessions.PollStarted(session);
            try
            {
                if (after < 0) after = chat.LastId;   // first poll: only new messages from now on
                var deadline = DateTime.UtcNow + PollWait;

                while (true)
                {
                    // grab the signal before looking, so nothing can slip in between
                    var changed = notifier.Changed;
                    var messages = chat.GetSince(user, after);
                    var presenceVersion = notifier.PresenceVersion;
                    var groupsVersion = notifier.GroupsVersion;

                    var remaining = deadline - DateTime.UtcNow;
                    if (messages.Count > 0 || presence != presenceVersion || groups != groupsVersion || remaining <= TimeSpan.Zero)
                    {
                        return Results.Ok(new
                        {
                            messages,
                            cursor = messages.Count > 0 ? messages.Max(m => m.Id) : after,   // where the next poll continues
                            presenceVersion,
                            presence = presence != presenceVersion ? connections.Presence() : null,
                            groupsVersion
                        });
                    }

                    await Task.WhenAny(changed, Task.Delay(remaining, ctx.RequestAborted));
                    if (ctx.RequestAborted.IsCancellationRequested) return Results.Empty;
                }
            }
            finally
            {
                sessions.PollEnded(session);
            }
        });

        app.MapPost("/api/rtt", (HttpContext ctx, RoundTripReport body, AuthService auth, MetricsService metrics) =>
        {
            if (auth.UserFrom(ctx) is null) return Results.Unauthorized();
            metrics.RecordRoundTrip(body.Ms);
            return Results.NoContent();
        });

        // sent with navigator.sendBeacon when the tab closes, so the session ends right away
        app.MapPost("/api/bye", (string session, HttpSessions sessions) =>
        {
            sessions.End(session);
            return Results.NoContent();
        });
    }

    private static void TouchSession(HttpContext ctx, string user, HttpSessions sessions)
    {
        var session = ctx.Request.Headers["X-Session"].ToString();
        if (session.Length > 0) sessions.Seen(session, user, ctx.Request.IsHttps ? "HTTPS" : "HTTP");
    }
}
