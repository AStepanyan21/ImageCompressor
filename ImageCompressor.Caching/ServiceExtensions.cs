using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Caching;

public static class ServiceExtensions
{
    /// <summary>
    /// Registers <see cref="ICacheService"/> on Redis (settings from the <see cref="RedisOptions.SectionName"/> section).
    /// </summary>
    public static IServiceCollection AddRedisCache(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RedisOptions>(configuration.GetSection(RedisOptions.SectionName));
        services.AddStackExchangeRedisCache(_ => { });
        services.AddOptions<RedisCacheOptions>().Configure<IOptions<RedisOptions>>((cache, redis) =>
        {
            cache.Configuration = redis.Value.Configuration;
            if (!string.IsNullOrWhiteSpace(redis.Value.Password))
                cache.Configuration += $",password={redis.Value.Password}";
        });
        services.AddScoped<ICacheService, CacheService>();

        return services;
    }
}
