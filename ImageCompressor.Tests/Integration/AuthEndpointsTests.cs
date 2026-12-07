using System.Net;
using System.Net.Http.Json;
using ImageCompressor.Models.Response;

namespace ImageCompressor.Tests.Integration;

[Collection(IntegrationTestCollection.Name)]
[Trait("Category", "Integration")]
public class AuthEndpointsTests(IntegrationTestFixture fixture)
{
    private const string Password = "Integration-pass-123";

    private static string NewUsername() => $"auth-{Guid.NewGuid():N}"[..24];

    [Fact]
    public async Task Register_SetsHttpOnlyStrictCookie_AndDoesNotReturnToken()
    {
        var client = fixture.CreateClient();
        var username = NewUsername();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { username, password = Password, confirmPassword = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(username, (await response.Content.ReadFromJsonAsync<CurrentUserResponseData>())!.Username);

        var cookie = Assert.Single(ApiTestHelpers.GetSetCookieHeaders(response),
            header => header.StartsWith(IntegrationTestFixture.CookieName + "="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Register_SignsTheUserIn()
    {
        var user = await fixture.CreateUserAsync();

        var me = await user.Client.GetFromJsonAsync<CurrentUserResponseData>("/api/auth/me");

        Assert.Equal(user.Username, me!.Username);
    }

    [Fact]
    public async Task Register_DuplicateUsername_Returns409()
    {
        var user = await fixture.CreateUserAsync();

        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/register",
            new { username = user.Username, password = Password, confirmPassword = Password });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await response.ReadErrorMessageAsync()));
        Assert.Null(ApiTestHelpers.GetAuthCookie(response));
    }

    [Fact]
    public async Task Register_PasswordsDoNotMatch_Returns400()
    {
        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/register",
            new { username = NewUsername(), password = Password, confirmPassword = Password + "x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Passwords do not match", await response.ReadErrorMessageAsync());
    }

    [Fact]
    public async Task Register_MissingField_Returns400WithMessage()
    {
        var response = await fixture.CreateClient().PostAsJsonAsync("/api/auth/register",
            new { username = NewUsername(), password = Password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(await response.ReadErrorMessageAsync()));
    }

    [Fact]
    public async Task Login_ValidCredentials_SetsCookie()
    {
        var user = await fixture.CreateUserAsync();
        var client = fixture.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login",
            new { username = user.Username, password = user.Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = ApiTestHelpers.GetAuthCookie(response);
        Assert.NotNull(cookie);

        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var me = await client.GetFromJsonAsync<CurrentUserResponseData>("/api/auth/me");
        Assert.Equal(user.Username, me!.Username);
    }

    [Fact]
    public async Task Login_UnknownUserAndWrongPassword_ReturnTheSame401()
    {
        var user = await fixture.CreateUserAsync();
        var client = fixture.CreateClient();

        var wrongPassword = await client.PostAsJsonAsync("/api/auth/login",
            new { username = user.Username, password = "Wrong-pass-123" });
        var unknownUser = await client.PostAsJsonAsync("/api/auth/login",
            new { username = NewUsername(), password = Password });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Equal(await wrongPassword.ReadErrorMessageAsync(), await unknownUser.ReadErrorMessageAsync());
        Assert.Null(ApiTestHelpers.GetAuthCookie(wrongPassword));
    }

    [Fact]
    public async Task Me_WithoutCookie_Returns401()
    {
        var response = await fixture.CreateClient().GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_ClearsCookie_AndRevokesTheSession()
    {
        var user = await fixture.CreateUserAsync();

        var response = await user.Client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cleared = Assert.Single(ApiTestHelpers.GetSetCookieHeaders(response),
            header => header.StartsWith(IntegrationTestFixture.CookieName + "="));
        Assert.StartsWith(IntegrationTestFixture.CookieName + "=;", cleared);

        // The JWT itself is still valid, but its Redis session is gone.
        var me = await user.Client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Logout_WithoutSession_StillSucceeds()
    {
        var response = await fixture.CreateClient().PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
