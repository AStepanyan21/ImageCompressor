using ImageCompressor.Authorization.Data;
using ImageCompressor.Authorization.Services;
using ImageCompressor.EntityFramework.Data;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Exceptions;
using ImageCompressor.Models.Request;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ImageCompressor.Tests.Authorization;

public class AuthServiceTests
{
    private readonly Mock<IUserRepository> _userRepositoryMock;
    private readonly Mock<IUserSessionService> _sessionServiceMock;
    private readonly Mock<IJwtTokenService> _jwtTokenServiceMock;
    private readonly PasswordHashService _passwordHashService = new();
    private readonly AuthService _authService;

    public AuthServiceTests()
    {
        _userRepositoryMock = new Mock<IUserRepository>();
        _sessionServiceMock = new Mock<IUserSessionService>();
        _jwtTokenServiceMock = new Mock<IJwtTokenService>();
        
        _authService = new AuthService(
            _sessionServiceMock.Object,
            _userRepositoryMock.Object,
            _jwtTokenServiceMock.Object,
            _passwordHashService,
            NullLogger<AuthService>.Instance);
    }

    private static string LegacySha256Hash(string password) =>
        Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(password)));

    private void SetupUser(User user)
    {
        _userRepositoryMock
            .Setup(r => r.GetUserByUsername(user.Username, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _jwtTokenServiceMock
            .Setup(j => j.CreateJwt(It.IsAny<IEnumerable<System.Security.Claims.Claim>>()))
            .Returns("jwt-token");
    }

    [Fact]
    public async Task Register_WithValidData_ReturnsTokenAndUsername()
    {
        // Arrange
        var request = new UserRegisterRequestData
        {
            Username = "testuser",
            Password = "password123",
            ConfirmPassword = "password123"
        };
        
        var createdUser = new User { UserId = 1, Username = "testuser", HashedPassword = "hashed" };
        _userRepositoryMock
            .Setup(r => r.CreateUser(It.IsAny<CreateUserData>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(createdUser);
        
        _jwtTokenServiceMock
            .Setup(j => j.CreateJwt(It.IsAny<IEnumerable<System.Security.Claims.Claim>>()))
            .Returns("jwt-token");

        // Act
        var result = await _authService.Register(request);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("testuser", result.Username);
        Assert.Equal("jwt-token", result.Token);
        _userRepositoryMock.Verify(r => r.CreateUser(
            It.Is<CreateUserData>(d => d.HashedPassword != "password123"
                                       && _passwordHashService.Verify(d.HashedPassword, "password123") == PasswordCheckResult.Success),
            It.IsAny<CancellationToken>()), Times.Once);
        _sessionServiceMock.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<UserSessionData>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Register_PasswordsDoNotMatch_ThrowsException()
    {
        // Arrange
        var request = new UserRegisterRequestData
        {
            Username = "testuser",
            Password = "password123",
            ConfirmPassword = "differentpassword"
        };

        // Act & Assert
        await Assert.ThrowsAsync<ApiException>(() => _authService.Register(request));
    }

    [Fact]
    public async Task Login_WithCorrectCredentials_ReturnsTokenAndUsername()
    {
        // Arrange
        var request = new UserLoginRequestData
        {
            Username = "testuser",
            Password = "password123"
        };
        
        var user = new User 
        { 
            UserId = 1, 
            Username = "testuser", 
            HashedPassword = _passwordHashService.Hash("password123")
        };
        
        _userRepositoryMock
            .Setup(r => r.GetUserByUsername(request.Username, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        
        _jwtTokenServiceMock
            .Setup(j => j.CreateJwt(It.IsAny<IEnumerable<System.Security.Claims.Claim>>()))
            .Returns("jwt-token");

        // Act
        var result = await _authService.Login(request);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("testuser", result.Username);
        Assert.Equal("jwt-token", result.Token);
    }

    [Fact]
    public async Task Login_WithWrongPassword_ThrowsException()
    {
        // Arrange
        var request = new UserLoginRequestData
        {
            Username = "testuser",
            Password = "wrongpassword"
        };
        
        var user = new User 
        { 
            UserId = 1, 
            Username = "testuser", 
            HashedPassword = _passwordHashService.Hash("password123")
        };
        
        _userRepositoryMock
            .Setup(r => r.GetUserByUsername(request.Username, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        // Act & Assert
        await Assert.ThrowsAsync<ApiException>(() => _authService.Login(request));
    }

    [Fact]
    public async Task Login_UnknownUser_ThrowsSameErrorAsWrongPassword()
    {
        // Arrange
        var request = new UserLoginRequestData
        {
            Username = "missing",
            Password = "password123"
        };

        _userRepositoryMock
            .Setup(r => r.GetUserByUsername("missing", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ApiException("User not found", 404));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ApiException>(() => _authService.Login(request));
        Assert.Equal(401, ex.StatusCode);
        Assert.Equal("Invalid username or password", ex.Message);
    }

    [Fact]
    public async Task Register_EmptyUsername_ThrowsBadRequest()
    {
        // Arrange
        var request = new UserRegisterRequestData
        {
            Username = "   ",
            Password = "password123",
            ConfirmPassword = "password123"
        };

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ApiException>(() => _authService.Register(request));
        Assert.Equal(400, ex.StatusCode);
        _userRepositoryMock.Verify(r => r.CreateUser(It.IsAny<CreateUserData>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Logout_WithValidSessionId_RemovesSession()
    {
        // Arrange
        var sessionId = "test-session-id";

        // Act
        await _authService.Logout(sessionId);

        // Assert
        _sessionServiceMock.Verify(c => c.RemoveAsync(sessionId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Logout_WithNullSessionId_DoesNotTouchSessions()
    {
        // Act
        await _authService.Logout(null);

        // Assert
        _sessionServiceMock.Verify(c => c.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Login_WithCurrentHash_DoesNotRehash()
    {
        SetupUser(new User { UserId = 1, Username = "testuser", HashedPassword = _passwordHashService.Hash("password123") });

        await _authService.Login(new UserLoginRequestData { Username = "testuser", Password = "password123" });

        _userRepositoryMock.Verify(r => r.UpdatePasswordHash(It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Login_WithLegacySha256Hash_SucceedsAndUpgradesHash()
    {
        SetupUser(new User { UserId = 7, Username = "legacy", HashedPassword = LegacySha256Hash("password123") });

        var result = await _authService.Login(new UserLoginRequestData { Username = "legacy", Password = "password123" });

        Assert.Equal("jwt-token", result.Token);
        _userRepositoryMock.Verify(r => r.UpdatePasswordHash(
            7,
            It.Is<string>(h => _passwordHashService.Verify(h, "password123") == PasswordCheckResult.Success),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Login_WithLegacyHashAndWrongPassword_ThrowsAndDoesNotRehash()
    {
        SetupUser(new User { UserId = 7, Username = "legacy", HashedPassword = LegacySha256Hash("password123") });

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _authService.Login(new UserLoginRequestData { Username = "legacy", Password = "wrong" }));

        Assert.Equal(401, ex.StatusCode);
        _userRepositoryMock.Verify(r => r.UpdatePasswordHash(It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Login_WhenRehashFails_StillSucceeds()
    {
        SetupUser(new User { UserId = 7, Username = "legacy", HashedPassword = LegacySha256Hash("password123") });
        _userRepositoryMock
            .Setup(r => r.UpdatePasswordHash(It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        var result = await _authService.Login(new UserLoginRequestData { Username = "legacy", Password = "password123" });

        Assert.Equal("jwt-token", result.Token);
    }
}
