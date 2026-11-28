using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using MsAuth.Grpc;

namespace ms_auth.Tests;

public sealed class RoleManagementTests : IDisposable
{
    private readonly AuthServiceTestFixture fixture = new();

    [Fact]
    public async Task AssignRole_AddsRoleAndLogsAssignment()
    {
        var user = await fixture.CreateUserAsync();

        var response = await fixture.Service.AssignRole(
            new AssignRoleRequest { UserId = user.Id.ToString("D"), RoleId = 1 },
            AuthServiceTestFixture.CreateCallContext());

        Assert.Contains(response.Roles, role => role.Id == 1 && role.Nombre == "admin");
        Assert.Equal(2, await fixture.DbContext.RolesUsers.CountAsync());
        fixture.Logger.Verify(
            logger => logger.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("Assigned role")),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task AssignRole_IsIdempotentWhenUserAlreadyHasRole()
    {
        var user = await fixture.CreateUserAsync();

        await fixture.Service.AssignRole(
            new AssignRoleRequest { UserId = user.Id.ToString("D"), RoleId = 2 },
            AuthServiceTestFixture.CreateCallContext());

        Assert.Single(await fixture.DbContext.RolesUsers.ToListAsync());
    }

    [Theory]
    [InlineData("not-a-guid", 1, StatusCode.NotFound)]
    [InlineData("00000000-0000-0000-0000-000000000001", 1, StatusCode.NotFound)]
    public async Task AssignRole_RejectsInvalidOrUnknownUser(
        string userId,
        int roleId,
        StatusCode expectedStatus)
    {
        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.AssignRole(
                new AssignRoleRequest { UserId = userId, RoleId = roleId },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(expectedStatus, exception.StatusCode);
    }

    [Fact]
    public async Task AssignRole_RejectsUnknownRole()
    {
        var user = await fixture.CreateUserAsync();

        var exception = await Assert.ThrowsAsync<RpcException>(() =>
            fixture.Service.AssignRole(
                new AssignRoleRequest { UserId = user.Id.ToString("D"), RoleId = 999 },
                AuthServiceTestFixture.CreateCallContext()));

        Assert.Equal(StatusCode.NotFound, exception.StatusCode);
    }

    [Fact]
    public async Task ListRoles_ReturnsRolesOrderedById()
    {
        var response = await fixture.Service.ListRoles(
            new ListRolesRequest(),
            AuthServiceTestFixture.CreateCallContext());

        Assert.Equal(new[] { 1, 2 }, response.Roles.Select(role => role.Id));
        Assert.Equal("admin", response.Roles[0].Nombre);
        Assert.Equal("user", response.Roles[1].Nombre);
    }

    public void Dispose() => fixture.Dispose();
}
