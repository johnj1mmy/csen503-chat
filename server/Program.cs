using ChatServer.Api;
using ChatServer.Data;
using ChatServer.Protocols.Http;
using ChatServer.Security;
using ChatServer.Services;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.Extensions.FileProviders;
using System.Net;
using System.Text.Json.Nodes;

// The server runs in a loop so the dashboard can switch HTTP/HTTPS:
// it saves the new setting, stops the server, and it starts again here.
var restart = true;
while (restart)
{
    restart = false;
    var builder = WebApplication.CreateBuilder(args);
    var config = builder.Configuration;

    var dataDir = Path.Combine(builder.Environment.ContentRootPath, config["Chat:DataFolder"] ?? "chat-data");
    var port = config.GetValue("Chat:Port", 5050);
    var setupPort = config.GetValue("Chat:SetupPort", 5080);
    var useHttps = string.Equals(config["Chat:Transport"], "Https", StringComparison.OrdinalIgnoreCase);

    // Transport setting: "Http" = plain HTTP on 5050.
    // "Https" = HTTPS (TLS) on 5050, plus plain HTTP on 5080 just for the
    // certificate setup page and the laptop dashboard.
    TlsCertificates? tls = useHttps ? new TlsCertificates(Path.Combine(dataDir, "certs")) : null;
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        if (tls is null)
        {
            kestrel.ListenAnyIP(port);
        }
        else
        {
            kestrel.ListenAnyIP(port, listen => listen.UseHttps(tls.ServerCertificate));
            kestrel.ListenAnyIP(setupPort);
        }
    });

    // Users, messages, groups and speed tests are stored in SQL Server.
    // Windows: LocalDB, which comes with Visual Studio. Mac/Linux: SQL Server on localhost:1433.
    var connectionString = config.GetConnectionString(OperatingSystem.IsWindows() ? "Windows" : "Mac")
        ?? throw new InvalidOperationException("No connection string in appsettings.json.");
    var database = new ChatDatabase(connectionString);
    try
    {
        database.EnsureCreated();
    }
    catch (Exception e) when (e is Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine($"Can't reach SQL Server: {e.Message}");
        Console.Error.WriteLine($"Connection string used: {connectionString}");
        Console.Error.WriteLine("Start SQL Server (see README, 'Database'), or fix ConnectionStrings in appsettings.json.");
        return 1;
    }
    Console.WriteLine($"Database: {database.DatabaseName} on SQL Server (tables ready)");

    builder.Services.AddSingleton(database);
    builder.Services.AddSingleton<MessageStore>();
    builder.Services.AddSingleton<UserStore>();
    builder.Services.AddSingleton<GroupStore>();
    builder.Services.AddSingleton(sp => new AuthService(sp.GetRequiredService<UserStore>(), Path.Combine(dataDir, "token.key")));

    builder.Services.AddSingleton<GroupService>();
    builder.Services.AddSingleton<ChatService>();
    builder.Services.AddSingleton<ConnectionManager>();
    builder.Services.AddSingleton<MetricsService>();
    builder.Services.AddSingleton<ChangeNotifier>();
    builder.Services.AddSingleton<HttpSessions>();
    builder.Services.AddHostedService<SessionSweeper>();

    var app = builder.Build();

    var connections = app.Services.GetRequiredService<ConnectionManager>();
    foreach (var user in app.Services.GetRequiredService<UserStore>().AllUsernames()) connections.AddKnownUser(user);

    // In HTTPS mode the plain-HTTP port only serves the setup page and the dashboard.
    // Anything to do with chatting gets sent to the HTTPS address instead.
    if (tls is not null)
    {
        string[] allowedOverHttp =
        {
            "/setup.html", "/ca.crt", "/dashboard.html", "/api/metrics", "/api/server-info", "/api/config",
            "/results.html", "/js/results.js", "/api/measurements", "/api/transport",
            "/css/", "/fonts/", "/js/setup.js", "/js/dashboard.js", "/js/lib/"
        };
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "/";
            if (ctx.Request.IsHttps || allowedOverHttp.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                await next();
                return;
            }
            if (path == "/")
            {
                ctx.Response.Redirect("/setup.html");
                return;
            }
            ctx.Response.Redirect($"https://{ctx.Request.Host.Host}:{port}{path}{ctx.Request.QueryString}");
        });
    }

    var clientFiles = new PhysicalFileProvider(Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "client")));
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = clientFiles });
    app.UseTlsLogging();

    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = clientFiles,
        OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
    });

    app.MapHttpChat();
    app.MapConnectionInfo(tls);
    app.MapAccountApi();
    app.MapGroupApi();
    app.MapMeasurementApi();

    // The phone downloads this once and installs it, so it trusts our HTTPS certificate.
    app.MapGet("/ca.crt", () => tls is null
        ? Results.NotFound()
        : Results.File(System.Text.Encoding.ASCII.GetBytes(tls.CaPem()), "application/x-x509-ca-cert", "csen503-chat-ca.crt"));

    app.MapGet("/api/config", (HttpContext ctx) =>
    {
        var handshake = ctx.Features.Get<ITlsHandshakeFeature>();
        return new
        {
            transport = useHttps ? "HTTPS" : "HTTP",
            port,
            tls = handshake is null ? null : new
            {
                version = handshake.Protocol.ToString().Replace("Tls", "TLS ").Replace("13", "1.3").Replace("12", "1.2"),
                cipher = handshake.NegotiatedCipherSuite?.ToString()
            }
        };
    });

    // Switch HTTP <-> HTTPS from the dashboard. Only the laptop itself may do this.
    app.MapPost("/api/transport", async (HttpContext ctx, TransportChange change) =>
    {
        var remote = ctx.Connection.RemoteIpAddress;
        if (remote is null || !IPAddress.IsLoopback(remote))
            return Results.Json(new { error = "Only the laptop running the server can switch." }, statusCode: 403);

        var wantHttps = string.Equals(change.Transport, "Https", StringComparison.OrdinalIgnoreCase);
        if (!wantHttps && !string.Equals(change.Transport, "Http", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "Transport must be Http or Https." });

        var settingsFile = Path.Combine(app.Environment.ContentRootPath, "appsettings.json");
        var settings = JsonNode.Parse(await File.ReadAllTextAsync(settingsFile))!.AsObject();
        var chat = settings["Chat"] as JsonObject ?? new JsonObject();
        settings["Chat"] = chat;
        chat["Transport"] = wantHttps ? "Https" : "Http";
        await File.WriteAllTextAsync(settingsFile, settings.ToJsonString(new() { WriteIndented = true }));

        restart = true;
        _ = Task.Delay(300).ContinueWith(_ => app.Lifetime.StopApplication());
        Console.WriteLine($"Switching to {(wantHttps ? "HTTPS" : "HTTP")}, restarting...");
        return Results.Ok(new
        {
            transport = wantHttps ? "HTTPS" : "HTTP",
            dashboard = $"http://localhost:{(wantHttps ? setupPort : port)}/dashboard.html"
        });
    });

    app.MapGet("/api/metrics", (MetricsService metrics) => metrics.Snapshot());

    app.MapGet("/api/server-info", () =>
    {
        var ips = NetworkInfo.LanIPv4Addresses();
        var scheme = useHttps ? "https" : "http";
        return new
        {
            transport = useHttps ? "HTTPS" : "HTTP",
            urls = ips.Select(ip => $"{scheme}://{ip}:{port}").ToList(),
            setupUrls = useHttps ? ips.Select(ip => $"http://{ip}:{setupPort}/setup.html").ToList() : new List<string>()
        };
    });

    app.Lifetime.ApplicationStarted.Register(() =>
    {
        var ips = NetworkInfo.LanIPv4Addresses();
        Console.WriteLine();
        Console.WriteLine($"=== CSEN 503 chat server running over {(useHttps ? "HTTPS" : "HTTP")} ===");
        foreach (var ip in ips)
        {
            Console.WriteLine($"  Phones:    {(useHttps ? "https" : "http")}://{ip}:{port}");
            if (useHttps) Console.WriteLine($"  Setup:     http://{ip}:{setupPort}/setup.html   (install the certificate once per phone)");
        }
        Console.WriteLine($"  Dashboard: http://localhost:{(useHttps ? setupPort : port)}/dashboard.html");
        Console.WriteLine($"  Results:   http://localhost:{(useHttps ? setupPort : port)}/results.html   (speed tests run from phones)");
        Console.WriteLine();
    });

    app.Run();
}
return 0;

record TransportChange(string Transport);
