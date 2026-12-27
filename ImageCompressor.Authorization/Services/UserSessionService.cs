using ImageCompressor.Authorization.Data;
using ImageCompressor.Authorization.Options;
using ImageCompressor.Caching;
using Microsoft.Extensions.Options;

namespace ImageCompressor.Authorization.Services;

/// <summary>Sessions of signed-in users. They live as long as the JWT (<see cref="AuthOptions.Lifetime"/>).</summary>
public interface IUserSessionService
{
    Task SetAsync(string sessionId, UserSessionData session, CancellationToken ct = default);

    /// <summary>Returns <c>null</c> when the session expired or was closed by a logout.</summary>
    Task<UserSessionData?> GetAsync(string sessionId, CancellationToken ct = default);

    Task RemoveAsync(string sessionId, CancellationToken ct = default);
}

internal class UserSessionService(ICacheService cache, IOptions<AuthOptions> options) : IUserSessionService
{
    private readonly TimeSpan _lifetime = TimeSpan.FromMinutes(options.Value.Lifetime);

    public Task SetAsync(string sessionId, UserSessionData session, CancellationToken ct = default) =>
        cache.SetAsync(Key(sessionId), session, _lifetime, ct);

    public Task<UserSessionData?> GetAsync(string sessionId, CancellationToken ct = default) =>
        cache.GetAsync<UserSessionData>(Key(sessionId), ct);

    public Task RemoveAsync(string sessionId, CancellationToken ct = default) =>
        cache.RemoveAsync(Key(sessionId), ct);

    private static string Key(string sessionId) => $"UserSession:{sessionId}";
}
