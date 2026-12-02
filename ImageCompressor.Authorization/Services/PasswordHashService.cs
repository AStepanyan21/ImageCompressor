using System.Security.Cryptography;
using System.Text;
using ImageCompressor.EntityFramework.Models;
using Microsoft.AspNetCore.Identity;

namespace ImageCompressor.Authorization.Services;

public enum PasswordCheckResult
{
    Failed,
    Success,

    /// <summary>Password is correct, but the stored hash is outdated and must be replaced.</summary>
    SuccessRehashNeeded
}

public interface IPasswordHashService
{
    string Hash(string password);
    PasswordCheckResult Verify(string hashedPassword, string password);
}

/// <summary>
/// Salted PBKDF2 hashing (ASP.NET Core Identity <see cref="PasswordHasher{TUser}"/>, a random salt per password
/// is stored inside the hash). Legacy unsalted SHA256 hashes are still accepted and reported as needing a rehash.
/// </summary>
internal class PasswordHashService : IPasswordHashService
{
    /// <summary>OWASP recommendation for PBKDF2-HMAC-SHA512.</summary>
    internal const int IterationCount = 210_000;

    private const int LegacySha256HashLength = 32;

    private readonly PasswordHasher<User> _hasher = new(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions
    {
        CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
        IterationCount = IterationCount
    }));

    public string Hash(string password) => _hasher.HashPassword(null!, password);

    public PasswordCheckResult Verify(string hashedPassword, string password)
    {
        if (string.IsNullOrEmpty(hashedPassword))
            return PasswordCheckResult.Failed;

        if (TryGetLegacyHash(hashedPassword, out var legacyHash))
        {
            var actual = SHA256.HashData(Encoding.UTF8.GetBytes(password));
            return CryptographicOperations.FixedTimeEquals(actual, legacyHash)
                ? PasswordCheckResult.SuccessRehashNeeded
                : PasswordCheckResult.Failed;
        }

        PasswordVerificationResult result;
        try
        {
            result = _hasher.VerifyHashedPassword(null!, hashedPassword, password);
        }
        catch (FormatException)
        {
            // Corrupted stored hash: treat as a wrong password instead of failing the request with 500.
            return PasswordCheckResult.Failed;
        }

        return result switch
        {
            PasswordVerificationResult.Success => PasswordCheckResult.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordCheckResult.SuccessRehashNeeded,
            _ => PasswordCheckResult.Failed
        };
    }

    /// <summary>Legacy format: base64 of a bare 32-byte SHA256 digest (Identity hashes are always longer).</summary>
    private static bool TryGetLegacyHash(string hashedPassword, out byte[] hash)
    {
        hash = [];
        Span<byte> buffer = stackalloc byte[LegacySha256HashLength + 1];
        if (!Convert.TryFromBase64String(hashedPassword, buffer, out var written) || written != LegacySha256HashLength)
            return false;

        hash = buffer[..written].ToArray();
        return true;
    }
}
