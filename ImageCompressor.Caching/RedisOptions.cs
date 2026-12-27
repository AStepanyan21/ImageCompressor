namespace ImageCompressor.Caching;

public record RedisOptions
{
    public const string SectionName = "Redis";

    /// <summary>StackExchange.Redis connection string, e.g. "localhost:6379".</summary>
    public string Configuration { get; init; } = string.Empty;

    /// <summary>Added to <see cref="Configuration"/> when not empty.</summary>
    public string Password { get; init; } = string.Empty;
}
