namespace ImageCompressor.Authorization.Data;

/// <summary>
/// Result of a successful login or registration. Not an API response: the token only goes to the HttpOnly cookie.
/// </summary>
public record AuthResult
{
    public required string Username { init; get; }
    public required string Token { init; get; }
}
