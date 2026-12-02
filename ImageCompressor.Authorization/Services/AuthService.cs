using System.Security.Claims;
using ImageCompressor.Authorization.Data;
using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Models.Request;
using ImageCompressor.Models.Response;
using Microsoft.Extensions.Logging;

namespace ImageCompressor.Authorization.Services;

public interface IAuthService
{
    Task Logout(string? sessionId, CancellationToken ct = default);
    Task<UserLoginResponseData> Login(UserLoginRequestData requestData, CancellationToken ct = default);
    Task<UserLoginResponseData> Register(UserRegisterRequestData requestData, CancellationToken ct = default);
}

internal class AuthService(
    ICacheService cacheService,
    IUserRepository userRepository,
    IJwtTokenService jwtTokenService,
    IPasswordHashService passwordHashService,
    ILogger<AuthService> logger) : IAuthService
{
    // Verified for unknown usernames so that a login attempt takes the same time whether the user exists or not.
    private static readonly Lazy<string> DummyHash = new(() => new PasswordHashService().Hash(Guid.NewGuid().ToString()));

    public async Task Logout(string? sessionId, CancellationToken ct = default)
    {
        if (sessionId is not null)
        {
            await cacheService.RemoveUserSessionAsync(sessionId, ct);
        }
    }

    public async Task<UserLoginResponseData> Login(UserLoginRequestData requestData, CancellationToken ct = default)
    {
        var username = requestData.Username.Trim();

        User user;
        try
        {
            user = await userRepository.GetUserByUsername(username, ct);
        }
        catch (BaseExceptions ex) when (ex.StatusCode == 404)
        {
            // Same answer (and similar timing) for unknown user and wrong password, so usernames cannot be enumerated.
            passwordHashService.Verify(DummyHash.Value, requestData.Password);
            throw InvalidCredentials();
        }

        var check = passwordHashService.Verify(user.HashedPassword, requestData.Password);
        if (check == PasswordCheckResult.Failed)
            throw InvalidCredentials();

        if (check == PasswordCheckResult.SuccessRehashNeeded)
            await RehashPassword(user, requestData.Password, ct);

        var claims = await GetUserClaimsIdentity(user, ct);
        var jwt = jwtTokenService.CreateJwt(claims.Claims);
        return new UserLoginResponseData()
        {
            Token = jwt,
            Username = user.Username
        };
    }

    public async Task<UserLoginResponseData> Register(UserRegisterRequestData requestData,
        CancellationToken ct = default)
    {
        var username = requestData.Username.Trim();
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(requestData.Password))
        {
            throw new BaseExceptions("Username and password are required");
        }

        if (requestData.Password != requestData.ConfirmPassword)
        {
            throw new BaseExceptions("Passwords do not match");
        }

        var user = await userRepository.CreateUser(new CreateUserData()
        {
            Username = username,
            HashedPassword = passwordHashService.Hash(requestData.Password)
        }, ct);
        var claims = await GetUserClaimsIdentity(user, ct);
        var jwt = jwtTokenService.CreateJwt(claims.Claims);
        return new UserLoginResponseData()
        {
            Token = jwt,
            Username = user.Username
        };
    }

    private static BaseExceptions InvalidCredentials() => new("Invalid username or password", 401);

    private async Task SetUserDataInCache(User user, string sessionId, CancellationToken ct = default)
    {
        await cacheService.SetUserSessionAsync(sessionId, new UserSessionData
        {
            UserId = user.UserId,
            Username = user.Username
        }, ct);
    }

    private async Task<ClaimsIdentity> GetUserClaimsIdentity(User user, CancellationToken ct = default)
    {
        string sessionId = Guid.NewGuid().ToString();
        await SetUserDataInCache(user, sessionId, ct);
        var claims = new List<Claim>
        {
            new Claim("SessionId", sessionId),
        };
        ClaimsIdentity claimsIdentity =
            new ClaimsIdentity(claims, "Token", ClaimsIdentity.DefaultNameClaimType,
                ClaimsIdentity.DefaultRoleClaimType);
        return claimsIdentity;
    }

    /// <summary>Upgrades an outdated (e.g. legacy unsalted SHA256) hash. Failure must not block the login.</summary>
    private async Task RehashPassword(User user, string password, CancellationToken ct)
    {
        try
        {
            await userRepository.UpdatePasswordHash(user.UserId, passwordHashService.Hash(password), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to upgrade password hash for user {UserId}", user.UserId);
        }
    }
}
