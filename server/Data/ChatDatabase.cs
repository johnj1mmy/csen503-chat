using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace ChatServer.Data;

// The SQL Server database. On start it creates the database and its tables if they
// don't exist yet (Data/Sql/Schema.sql), so there's nothing to set up by hand.
public class ChatDatabase
{
    private readonly string _connectionString;

    public ChatDatabase(string connectionString)
    {
        _connectionString = connectionString;
        DatabaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (string.IsNullOrWhiteSpace(DatabaseName))
            throw new InvalidOperationException("The connection string needs a Database=... name.");
    }

    public string DatabaseName { get; }

    public SqlConnection Open()
    {
        var connection = new SqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public void EnsureCreated()
    {
        // Step 1: connect to master and create our database if it's missing.
        var master = new SqlConnectionStringBuilder(_connectionString) { InitialCatalog = "master" };
        using (var connection = new SqlConnection(master.ConnectionString))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                IF DB_ID(@name) IS NULL
                BEGIN
                    DECLARE @sql NVARCHAR(300) = N'CREATE DATABASE ' + QUOTENAME(@name);
                    EXEC (@sql);
                END
                """;
            create.Parameters.AddWithValue("@name", DatabaseName);
            create.ExecuteNonQuery();
        }

        // Step 2: create the tables inside it.
        var schemaFile = Path.Combine(AppContext.BaseDirectory, "Data", "Sql", "Schema.sql");
        var batches = Regex.Split(File.ReadAllText(schemaFile), @"^\s*GO\s*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);
        using var db = Open();
        foreach (var batch in batches.Where(b => b.Split('\n').Any(line => line.Trim().Length > 0 && !line.Trim().StartsWith("--"))))
        {
            using var command = db.CreateCommand();
            command.CommandText = batch;
            command.ExecuteNonQuery();
        }
    }

    public SqlCommand Command(SqlConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
}
