using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taskel.Api.Data;

namespace Taskel.Api.Tests;

/// <summary>
/// Creates and drops the databases of the tests. Never through a running API: its background services connect to the
/// database on their own, and a connection cut by the drop would be handed to whoever asks for one next (57P01).
/// </summary>
public static class TestDatabase
{
    /// <summary>An empty database with every table. To be called before the API that uses it starts.</summary>
    public static async Task RecreateAsync(string connectionString)
    {
        await DropAsync(connectionString);
        // Connections of its own, closed for good after each use, so that none is left for the API.
        var alone = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString;
        await using var db = new TaskelDbContext(new DbContextOptionsBuilder<TaskelDbContext>().UseNpgsql(alone).Options);
        await db.Database.MigrateAsync();
    }

    /// <summary>
    /// Drops the database, if there is one. Not with FORCE: that fails while PostgreSQL's own autovacuum is working in
    /// it (42501), where a plain drop asks it to stop and waits. To be called once the API has stopped.
    /// </summary>
    public static async Task DropAsync(string connectionString)
    {
        var target = new NpgsqlConnectionStringBuilder(connectionString);
        var name = target.Database ?? throw new InvalidOperationException("The connection string names no database.");
        await using (var pooled = new NpgsqlConnection(connectionString)) NpgsqlConnection.ClearPool(pooled);

        await using var server = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false }.ConnectionString);
        await server.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name.Replace("\"", "\"\"")}\"", server);
        await drop.ExecuteNonQueryAsync();
    }
}
