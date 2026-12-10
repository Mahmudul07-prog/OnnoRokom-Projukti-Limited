using System.Text.Json;
using StackExchange.Redis;

namespace StudentFeeLedger.Api.Infrastructure;

/// <summary>
/// Read-through cache for slow-changing reference data. Redis is an optimisation only:
/// PostgreSQL is the single source of truth and every Redis failure silently falls back to it,
/// so the ledger stays correct (and available) even when Redis is down.
/// </summary>
public interface ICacheService
{
    Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory);
    Task InvalidateAsync(params string[] keys);
    Task<bool> PingAsync();
    bool Enabled { get; }
}

public sealed class RedisCacheService : ICacheService, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Lazy<ConnectionMultiplexer?> _mux;
    private readonly ILogger<RedisCacheService> _log;
    private const string Prefix = "sfl:v1:";

    public RedisCacheService(string connectionString, ILogger<RedisCacheService> log)
    {
        _log = log;
        _mux = new Lazy<ConnectionMultiplexer?>(() =>
        {
            try
            {
                var options = ConfigurationOptions.Parse(connectionString);
                options.AbortOnConnectFail = false;      // keep retrying in the background
                options.ConnectTimeout = 1500;
                options.SyncTimeout = 1500;
                options.AsyncTimeout = 1500;
                return ConnectionMultiplexer.Connect(options);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Redis connection could not be created; running without cache.");
                return null;
            }
        });
    }

    public bool Enabled => true;

    private IDatabase? Db => _mux.Value is { IsConnected: true } m ? m.GetDatabase() : null;

    public async Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory)
    {
        var fullKey = Prefix + key;
        try
        {
            var db = Db;
            if (db is not null)
            {
                var hit = await db.StringGetAsync(fullKey);
                if (hit.HasValue)
                {
                    var value = JsonSerializer.Deserialize<T>((string)hit!, Json);
                    if (value is not null) return value;
                }
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Redis read failed for {Key}; falling back to the database.", key);
        }

        var fresh = await factory();

        try
        {
            var db = Db;
            if (db is not null)
                await db.StringSetAsync(fullKey, JsonSerializer.Serialize(fresh, Json), ttl);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Redis write failed for {Key}.", key);
        }

        return fresh;
    }

    public async Task InvalidateAsync(params string[] keys)
    {
        try
        {
            var db = Db;
            if (db is null) return;
            await db.KeyDeleteAsync(keys.Select(k => (RedisKey)(Prefix + k)).ToArray());
        }
        catch (Exception ex)
        {
            // Entries still expire by TTL, so a failed invalidation is bounded staleness, never wrong ledger data.
            _log.LogWarning(ex, "Redis invalidation failed for {Keys}.", string.Join(",", keys));
        }
    }

    public async Task<bool> PingAsync()
    {
        try
        {
            var db = Db;
            if (db is null) return false;
            await db.PingAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_mux.IsValueCreated) _mux.Value?.Dispose();
    }
}

/// <summary>Used when no Redis connection string is configured.</summary>
public sealed class NoCacheService : ICacheService
{
    public bool Enabled => false;
    public Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<Task<T>> factory) => factory();
    public Task InvalidateAsync(params string[] keys) => Task.CompletedTask;
    public Task<bool> PingAsync() => Task.FromResult(false);
}

public static class CacheKeys
{
    public const string Branches = "branches";
    public const string Programs = "programs";
}
