namespace ImageCompressor.Authorization.Options;

public record AuthOptions
{
    public const string SectionName = "AuthOptions";

    /// <summary>Minutes, for the JWT, the cookie and the session.</summary>
    public int Lifetime { get; init; }
    public string SigningKey { get; init; } = string.Empty;
    public string CookieKeyName { get; init; } = "access_token";
    public bool HttpOnly { get; init; } = true;
    public bool Secure { get; init; } = true;
}