using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;

namespace ImageCompressor.Caching;

/// <summary>Values stored as JSON under string keys. Knows nothing about what is stored: callers own their keys.</summary>
public interface ICacheService
{
    Task SetAsync<T>(string key, T value, TimeSpan lifetime, CancellationToken ct = default);

    /// <summary>Returns <c>default</c> when the key is missing or expired.</summary>
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);

    Task RemoveAsync(string key, CancellationToken ct = default);
}

internal class CacheService(IDistributedCache cache) : ICacheService
{
    public Task SetAsync<T>(string key, T value, TimeSpan lifetime, CancellationToken ct = default) =>
        cache.SetStringAsync(key, JsonSerializer.Serialize(value), new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = lifetime
        }, ct);

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var json = await cache.GetStringAsync(key, ct);
        return json is null ? default : JsonSerializer.Deserialize<T>(json);
    }

    public Task RemoveAsync(string key, CancellationToken ct = default) => cache.RemoveAsync(key, ct);
}
