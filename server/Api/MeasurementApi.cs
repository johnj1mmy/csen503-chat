using ChatServer.Data;
using ChatServer.Data.Models;
using ChatServer.Services;

namespace ChatServer.Api;

public record MeasurementRequest(string? Label, int MessageBytes, List<double>? SamplesMs);

// Phones post their round-trip timings here; /results.html shows them as a table for the report.
public static class MeasurementApi
{
    public static void MapMeasurementApi(this WebApplication app)
    {
        app.MapPost("/api/measurements", (HttpContext ctx, MeasurementRequest body, AuthService auth, ConnectionManager connections, ChatDatabase db) =>
        {
            var user = auth.UserFrom(ctx);
            if (user is null) return Results.Unauthorized();
            if (body.SamplesMs is not { Count: > 0 }) return Results.BadRequest(new { error = "No samples." });

            var m = new Measurement
            {
                AtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                User = user,
                Label = (body.Label ?? "").Trim(),
                Transport = ctx.Request.IsHttps ? "HTTPS" : "HTTP",
                MessageBytes = body.MessageBytes,
                ConnectedClients = connections.ActiveConnections,
                SamplesMs = body.SamplesMs.Where(s => s is >= 0 and < 60_000).ToList()
            };
            Save(db, m);
            return Results.Ok(Summarize(m));
        });

        app.MapGet("/api/measurements", (ChatDatabase db) => Load(db).OrderBy(m => m.AtMs).Select(Summarize));
    }

    // One row in dbo.Measurements, and one row per timing in dbo.MeasurementSamples.
    private static void Save(ChatDatabase db, Measurement m)
    {
        using var connection = db.Open();
        using var transaction = connection.BeginTransaction();
        int id;
        using (var command = db.Command(connection, """
            INSERT INTO dbo.Measurements (AtMs, Username, Label, Transport, MessageBytes, ConnectedClients)
            OUTPUT INSERTED.Id
            VALUES (@at, @user, @label, @transport, @bytes, @clients);
            """,
            ("@at", m.AtMs), ("@user", m.User), ("@label", m.Label.Length > 100 ? m.Label[..100] : m.Label),
            ("@transport", m.Transport), ("@bytes", m.MessageBytes), ("@clients", m.ConnectedClients)))
        {
            command.Transaction = transaction;
            id = (int)command.ExecuteScalar()!;
        }
        for (var i = 0; i < m.SamplesMs.Count; i++)
        {
            using var command = db.Command(connection,
                "INSERT INTO dbo.MeasurementSamples (MeasurementId, Seq, Ms) VALUES (@id, @seq, @ms);",
                ("@id", id), ("@seq", i), ("@ms", m.SamplesMs[i]));
            command.Transaction = transaction;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private static List<Measurement> Load(ChatDatabase db)
    {
        var byId = new Dictionary<int, Measurement>();
        using var connection = db.Open();
        using (var command = db.Command(connection,
            "SELECT Id, AtMs, Username, Label, Transport, MessageBytes, ConnectedClients FROM dbo.Measurements;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                byId[reader.GetInt32(0)] = new Measurement
                {
                    AtMs = reader.GetInt64(1), User = reader.GetString(2), Label = reader.GetString(3),
                    Transport = reader.GetString(4), MessageBytes = reader.GetInt32(5), ConnectedClients = reader.GetInt32(6)
                };
        }
        using (var command = db.Command(connection, "SELECT MeasurementId, Ms FROM dbo.MeasurementSamples ORDER BY MeasurementId, Seq;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                if (byId.TryGetValue(reader.GetInt32(0), out var m)) m.SamplesMs.Add(reader.GetDouble(1));
        }
        return byId.Values.ToList();
    }

    private static object Summarize(Measurement m)
    {
        var s = m.SamplesMs.OrderBy(x => x).ToList();
        double Pick(double q) => s.Count == 0 ? 0 : s[Math.Min(s.Count - 1, (int)Math.Floor(q * s.Count))];
        return new
        {
            m.AtMs, m.User, m.Label, m.Transport, m.MessageBytes, m.ConnectedClients,
            n = s.Count,
            median = Math.Round(Pick(0.5), 1),
            mean = Math.Round(s.Count == 0 ? 0 : s.Average(), 1),
            p95 = Math.Round(Pick(0.95), 1),
            min = Math.Round(s.FirstOrDefault(), 1),
            max = Math.Round(s.LastOrDefault(), 1)
        };
    }
}
