using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using ms_auth.Entities;
using MsAuth.Grpc;

namespace ms_auth.Tests;

public sealed class TokenSessionTests : IDisposable
{
    private readonly AuthServiceTestFixture fixture = new();

    [Fact]
    public async Task RefreshToken_RotatesTokensAndRevokesPreviousAccessToken()
    {
        var user = await fixture.CreateUserAsync();
        var initial = await fixture.Service.Login(
            new LoginRequest { Email = user.Email, Password = "Password123!", UserAgent = "test-agent" },
            AuthServiceTestFixture.CreateCallContext());

        var refreshed = await fixture.Service.RefreshToken(
            new RefreshTokenRequest { RefreshToken = initial.RefreshToken },
            AuthServiceTestFixture.CreateCallContext());

        Assert.NotEqual(initial.AccessToken, refreshed.AccessToken);
        Assert.NotEqual(initial.RefreshToken, refreshed.RefreshToken);
        Assert.Equal("test-agent", (await fixture.DbContext.Sessions.SingleAsync()).UserAgent);
        Assert.False((await fixture.Service.ValidateToken(
            new ValidateTokenRequest { AccessToken = initial.AccessToken },
            AuthServiceTestFixture.CreateCallContext())).Valid);
        Assert.True((await fixture.Service.ValidateToken(
            new ValidateTokenRequest { AccessToken = refreshed.AccessToken },
            AuthServiceTestFixture.CreateCallContext())).Valid);

        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.RefreshToken(
                new RefreshTokenRequest { RefreshToken = initial.RefreshToken },
                AuthServiceTestFixture.CreateCallContext()));
        Assert.Equal(StatusCode.Unauthenticated, exception.StatusCode);
    }

    [Fact]
    public async Task RefreshToken_RejectsExpiredTokenAndDeletesSession()
    {
        var user = await fixture.CreateUserAsync();
        fixture.DbContext.Sessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            UserAgent = "expired-test",
            TokenHash = AuthServiceTestFixture.HashToken("old-access-token"),
            RefreshTokenHash = AuthServiceTestFixture.HashToken("old-refresh-token"),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            RefreshExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await fixture.DbContext.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.RefreshToken(
                new RefreshTokenRequest { RefreshToken = "old-refresh-token" },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.Unauthenticated, exception.StatusCode);
        Assert.Empty(await fixture.DbContext.Sessions.ToListAsync());
    }

    [Fact]
    public async Task RefreshToken_RejectsBlankToken()
    {
        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.RefreshToken(
                new RefreshTokenRequest { RefreshToken = " " },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.Unauthenticated, exception.StatusCode);
    }

    [Fact]
    public async Task Logout_RemovesSessionAndTokenCannotBeValidated()
    {
        var user = await fixture.CreateUserAsync();
        var authResponse = await fixture.Service.Login(
            new LoginRequest { Email = user.Email, Password = "Password123!" },
            AuthServiceTestFixture.CreateCallContext());

        var logout = await fixture.Service.Logout(
            new LogoutRequest { AccessToken = authResponse.AccessToken },
            AuthServiceTestFixture.CreateCallContext());
        var validation = await fixture.Service.ValidateToken(
            new ValidateTokenRequest { AccessToken = authResponse.AccessToken },
            AuthServiceTestFixture.CreateCallContext());

        Assert.True(logout.Success);
        Assert.False(validation.Valid);
        Assert.Equal("revoked", validation.Reason);
        Assert.Empty(await fixture.DbContext.Sessions.ToListAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown-token")]
    public async Task Logout_ReturnsFalseForBlankOrUnknownToken(string token)
    {
        var response = await fixture.Service.Logout(
            new LogoutRequest { AccessToken = token },
            AuthServiceTestFixture.CreateCallContext());

        Assert.False(response.Success);
    }

    [Fact]
    public async Task ValidateToken_ReturnsMalformedForBlankToken()
    {
        var response = await fixture.Service.ValidateToken(
            new ValidateTokenRequest { AccessToken = " " },
            AuthServiceTestFixture.CreateCallContext());

        Assert.False(response.Valid);
        Assert.Equal("malformed", response.Reason);
    }

    [Fact]
    public async Task ValidateToken_DeletesExpiredSession()
    {
        var user = await fixture.CreateUserAsync();
        fixture.DbContext.Sessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            UserAgent = "expired-test",
            TokenHash = AuthServiceTestFixture.HashToken("expired-access-token"),
            RefreshTokenHash = AuthServiceTestFixture.HashToken("expired-refresh-token"),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            RefreshExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await fixture.DbContext.SaveChangesAsync();

        var response = await fixture.Service.ValidateToken(
            new ValidateTokenRequest { AccessToken = "expired-access-token" },
            AuthServiceTestFixture.CreateCallContext());

        Assert.False(response.Valid);
        Assert.Equal("expired", response.Reason);
        Assert.Empty(await fixture.DbContext.Sessions.ToListAsync());
    }

    public void Dispose() => fixture.Dispose();
}
