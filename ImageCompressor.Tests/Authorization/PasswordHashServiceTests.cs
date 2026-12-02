using System.Security.Cryptography;
using System.Text;
using ImageCompressor.Authorization.Services;
using ImageCompressor.EntityFramework.Models;
using Microsoft.AspNetCore.Identity;

namespace ImageCompressor.Tests.Authorization;

public class PasswordHashServiceTests
{
    private readonly PasswordHashService _service = new();

    [Fact]
    public void Hash_SamePassword_ProducesDifferentSaltedHashes()
    {
        var first = _service.Hash("password123");
        var second = _service.Hash("password123");

        Assert.NotEqual(first, second);
        Assert.NotEqual(LegacyHash("password123"), first);
    }

    [Fact]
    public void Verify_CorrectPassword_Succeeds()
    {
        var hash = _service.Hash("password123");

        Assert.Equal(PasswordCheckResult.Success, _service.Verify(hash, "password123"));
    }

    [Fact]
    public void Verify_WrongPassword_Fails()
    {
        var hash = _service.Hash("password123");

        Assert.Equal(PasswordCheckResult.Failed, _service.Verify(hash, "password124"));
    }

    [Fact]
    public void Verify_LegacySha256Hash_RequiresRehash()
    {
        Assert.Equal(PasswordCheckResult.SuccessRehashNeeded, _service.Verify(LegacyHash("password123"), "password123"));
    }

    [Fact]
    public void Verify_LegacySha256HashWrongPassword_Fails()
    {
        Assert.Equal(PasswordCheckResult.Failed, _service.Verify(LegacyHash("password123"), "wrong"));
    }

    [Fact]
    public void Verify_HashWithFewerIterations_RequiresRehash()
    {
        var weakHasher = new PasswordHasher<User>(Microsoft.Extensions.Options.Options.Create(
            new PasswordHasherOptions { IterationCount = 10_000 }));
        var weakHash = weakHasher.HashPassword(null!, "password123");

        Assert.Equal(PasswordCheckResult.SuccessRehashNeeded, _service.Verify(weakHash, "password123"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-base64!")]
    [InlineData("AAAA")]
    public void Verify_MalformedHash_Fails(string hash)
    {
        Assert.Equal(PasswordCheckResult.Failed, _service.Verify(hash, "password123"));
    }

    private static string LegacyHash(string password) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password)));
}
