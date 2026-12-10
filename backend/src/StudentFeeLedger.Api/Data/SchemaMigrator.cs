using System.Reflection;
using Dapper;
using Npgsql;

namespace StudentFeeLedger.Api.Data;

public sealed record PostgresSettings(string ConnectionString);

/// <summary>
/// Applies the embedded *.sql scripts in order on startup. Safe with many instances starting together:
/// a session-level advisory lock makes exactly one instance run the migrations while the rest wait.
/// Waits (with retries) for PostgreSQL to come up, so docker-compose start order does not matter.
/// </summary>
public sealed class SchemaMigrator(NpgsqlDataSource dataSource, PostgresSettings settings, ILogger<SchemaMigrator> log) : IHostedService
{
    private const long AdvisoryLockKey = 727_001;

    public async Task StartAsync(CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            try
            {
                await MigrateAsync(ct);
                return;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
            {
                await EnsureDatabaseAsync(ct);
            }
            catch (Exception ex) when (DateTime.UtcNow < deadline && !ct.IsCancellationRequested && IsConnectivityProblem(ex))
            {
                log.LogWarning("PostgreSQL not ready yet ({Message}). Retrying in 2s...", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }

    /// <summary>Creates the target database when it does not exist yet (first run), via the maintenance database.</summary>
    private async Task EnsureDatabaseAsync(CancellationToken ct)
    {
        var target = new NpgsqlConnectionStringBuilder(settings.ConnectionString);
        var dbName = target.Database!;
        target.Database = "postgres";
        log.LogInformation("Database {Database} does not exist - creating it.", dbName);
        await using var admin = new NpgsqlConnection(target.ConnectionString);
        await admin.OpenAsync(ct);
        try
        {
            await admin.ExecuteAsync($"CREATE DATABASE \"{dbName.Replace("\"", "\"\"")}\"");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.DuplicateDatabase)
        {
            // another instance created it first
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private static bool IsConnectivityProblem(Exception ex) =>
        ex is NpgsqlException or System.Net.Sockets.SocketException or TimeoutException ||
        ex.InnerException is not null && IsConnectivityProblem(ex.InnerException);

    private async Task MigrateAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync("SELECT pg_advisory_lock(@k)", new { k = AdvisoryLockKey });
        try
        {
            await conn.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS schema_migrations (version text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())");

            var applied = (await conn.QueryAsync<string>("SELECT version FROM schema_migrations")).ToHashSet();
            var assembly = Assembly.GetExecutingAssembly();
            var scripts = assembly.GetManifestResourceNames()
                .Where(n => n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.Ordinal);

            foreach (var resource in scripts)
            {
                var version = resource[(resource.LastIndexOf("Migrations.", StringComparison.Ordinal) + "Migrations.".Length)..];
                if (applied.Contains(version)) continue;

                string sql;
                await using (var stream = assembly.GetManifestResourceStream(resource)!)
                using (var reader = new StreamReader(stream))
                    sql = await reader.ReadToEndAsync(ct);

                await using var tx = await conn.BeginTransactionAsync(ct);
                await conn.ExecuteAsync(sql, transaction: tx);
                await conn.ExecuteAsync("INSERT INTO schema_migrations (version) VALUES (@version)", new { version }, tx);
                await tx.CommitAsync(ct);
                log.LogInformation("Applied migration {Version}", version);
            }
        }
        finally
        {
            await conn.ExecuteAsync("SELECT pg_advisory_unlock(@k)", new { k = AdvisoryLockKey });
        }
    }
}
