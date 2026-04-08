using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace TwitterClone.Infrastructure;

public interface IJsonCache
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default);

    Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default);

    Task RemoveAsync(string key, CancellationToken cancellationToken = default);
}

public static class CacheKeys
{
    public static string HomeFeed(string userId) => $"home-feed:{userId}";

    public static string PublicFeed() => "public-feed:first-page";

    public static string UserTimeline(string username) => $"user-timeline:{username.ToLowerInvariant()}";

    public static string UserProfile(string username) => $"user-profile:{username.ToLowerInvariant()}";
}

public sealed class DistributedJsonCache(
    IDistributedCache cache,
    IOptions<CacheOptions> options,
    ILogger<DistributedJsonCache> logger) : IJsonCache
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly TimeSpan _defaultTtl = TimeSpan.FromSeconds(Math.Max(options.Value.DefaultTtlSeconds, 30));

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            var payload = await cache.GetAsync(key, cancellationToken);
            return payload is null ? default : JsonSerializer.Deserialize<T>(payload, SerializerOptions);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Cache read failed for key {CacheKey}. Falling back to the database.", key);
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions);
            await cache.SetAsync(
                key,
                payload,
                new DistributedCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = ttl <= TimeSpan.Zero ? _defaultTtl : ttl
                },
                cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Cache write failed for key {CacheKey}.", key);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            await cache.RemoveAsync(key, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Cache eviction failed for key {CacheKey}.", key);
        }
    }
}
