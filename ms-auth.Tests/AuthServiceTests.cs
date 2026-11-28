using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using ms_auth.Entities;
using MsAuth.Grpc;

namespace ms_auth.Tests;

public sealed class AuthServiceTests : IDisposable
{
    private readonly AuthServiceTestFixture fixture = new();

    [Fact]
    public async Task Register_NormalizesEmailAndName_AndPersistsUserAndSession()
    {
        var response = await fixture.Service.Register(
            new RegisterRequest
            {
                Email = "  USER@Example.com ",
                Nombre = "  Ada Lovelace  ",
                Password = "Password123!"
            },
            AuthServiceTestFixture.CreateCallContext());

        var user = await fixture.DbContext.Users
            .Include(candidate => candidate.UserRoles)
            .ThenInclude(userRole => userRole.Role)
            .SingleAsync();
        var session = await fixture.DbContext.Sessions.SingleAsync();

        Assert.Equal("user@example.com", user.Email);
        Assert.Equal("Ada Lovelace", user.Nombre);
        Assert.True(BCrypt.Net.BCrypt.Verify("Password123!", user.PasswordHash));
        Assert.Equal("user", response.User.Roles.Single().Nombre);
        Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(response.RefreshToken));
        Assert.NotEqual(response.AccessToken, session.TokenHash);
        Assert.Equal(AuthServiceTestFixture.HashToken(response.AccessToken), session.TokenHash);
        Assert.Equal(AuthServiceTestFixture.HashToken(response.RefreshToken), session.RefreshTokenHash);
    }

    [Theory]
    [InlineData("", "Ada", "Password123!")]
    [InlineData("bad-email", "Ada", "Password123!")]
    [InlineData("ada@example.com", "Ada", "short")]
    [InlineData("ada@example.com", " ", "Password123!")]
    public async Task Register_RejectsInvalidInput(
        string email,
        string name,
        string password)
    {
        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.Register(
                new RegisterRequest { Email = email, Nombre = name, Password = password },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.InvalidArgument, exception.StatusCode);
        Assert.Empty(await fixture.DbContext.Users.ToListAsync());
    }

    [Fact]
    public async Task Register_RejectsExistingEmail()
    {
        await fixture.CreateUserAsync();

        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.Register(
                new RegisterRequest
                {
                    Email = "USER@example.com",
                    Nombre = "Another User",
                    Password = "Password123!"
                },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.AlreadyExists, exception.StatusCode);
        Assert.Single(await fixture.DbContext.Users.ToListAsync());
    }

    [Fact]
    public async Task Register_FailsWhenDefaultRoleIsMissing()
    {
        var defaultRole = await fixture.DbContext.Roles.SingleAsync(role => role.Id == 2);
        fixture.DbContext.Roles.Remove(defaultRole);
        await fixture.DbContext.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.Register(
                new RegisterRequest
                {
                    Email = "new@example.com",
                    Nombre = "New User",
                    Password = "Password123!"
                },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.Internal, exception.StatusCode);
        Assert.Empty(await fixture.DbContext.Users.ToListAsync());
    }

    [Fact]
    public async Task Login_WithValidCredentials_CreatesSession()
    {
        var user = await fixture.CreateUserAsync();

        var response = await fixture.Service.Login(
            new LoginRequest
            {
                Email = user.Email,
                Password = "Password123!",
                UserAgent = "unit-test-agent"
            },
            AuthServiceTestFixture.CreateCallContext());

        var session = await fixture.DbContext.Sessions.SingleAsync();
        Assert.Equal(user.Id, session.UserId);
        Assert.Equal("unit-test-agent", session.UserAgent);
        Assert.Equal(AuthServiceTestFixture.HashToken(response.AccessToken), session.TokenHash);
        Assert.Equal(user.Id.ToString("D"), response.User.Id);
    }

    [Fact]
    public async Task Login_WithInvalidPassword_ReturnsUnauthenticated()
    {
        var user = await fixture.CreateUserAsync();

        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.Login(
                new LoginRequest { Email = user.Email, Password = "WrongPassword!" },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.Unauthenticated, exception.StatusCode);
        Assert.Empty(await fixture.DbContext.Sessions.ToListAsync());
    }

    [Fact]
    public async Task Login_WithInactiveUser_ReturnsPermissionDenied()
    {
        var user = await fixture.CreateUserAsync(active: false);

        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.Login(
                new LoginRequest { Email = user.Email, Password = "Password123!" },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.PermissionDenied, exception.StatusCode);
        Assert.Empty(await fixture.DbContext.Sessions.ToListAsync());
    }

    public void Dispose() => fixture.Dispose();
}
