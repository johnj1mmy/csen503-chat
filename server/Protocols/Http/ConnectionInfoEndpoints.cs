using System.Collections.Concurrent;
using ChatServer.Security;
using ChatServer.Services;
using Microsoft.AspNetCore.Connections.Features;

namespace ChatServer.Protocols.Http;

// GET /api/connection: protocol and negotiated TLS details for this connection
public static class ConnectionInfoEndpoints
{
    private static readonly ConcurrentDictionary<string, byte> LoggedConnections = new();

    public static void UseTlsLogging(this WebApplication app)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TLS");
        app.Use(async (ctx, next) =>
        {
            var tls = ctx.Features.Get<ITlsHandshakeFeature>();
            if (tls is not null && LoggedConnections.TryAdd(ctx.Connection.Id, 0))
            {
                log.LogInformation("New {Version} connection from {Client}: {Cipher}",
                    TlsVersionName(tls), ctx.Connection.RemoteIpAddress, tls.NegotiatedCipherSuite);
                if (LoggedConnections.Count > 5000) LoggedConnections.Clear();
            }
            await next();
        });
    }

    public static void MapConnectionInfo(this WebApplication app, TlsCertificates? certificates)
    {
        app.MapGet("/api/connection", (HttpContext ctx, AuthService auth) =>
        {
            if (auth.UserFrom(ctx) is null) return Results.Unauthorized();

            var tls = ctx.Features.Get<ITlsHandshakeFeature>();
            var server = certificates?.ServerCertificate;

            return Results.Ok(new
            {
                protocol = ctx.Request.IsHttps ? "HTTPS" : "HTTP",
                httpVersion = ctx.Request.Protocol,
                client = ctx.Connection.RemoteIpAddress?.ToString(),
                serverPort = ctx.Connection.LocalPort,
                tls = tls is null ? null : new
                {
                    version = TlsVersionName(tls),
                    cipherSuite = tls.NegotiatedCipherSuite?.ToString(),
                    keyExchange = "ECDHE (X25519)",
                    certificate = server?.Subject,
                    issuedBy = server?.Issuer,
                    validUntil = server?.NotAfter.ToString("yyyy-MM-dd")
                },
                encrypted = tls is not null
            });
        });
    }

    private static string TlsVersionName(ITlsHandshakeFeature tls) =>
        tls.Protocol.ToString().Replace("Tls", "TLS ").Replace("13", "1.3").Replace("12", "1.2");
}
