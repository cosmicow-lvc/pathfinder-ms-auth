using System.Security.Cryptography;
using System.Text;
using Grpc.Core;
using Grpc.Core.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using ms_auth.Data;
using ms_auth.Entities;
using ms_auth.Services;

namespace ms_auth.Tests;

internal sealed class AuthServiceTestFixture : IDisposable
{
    private readonly SqliteConnection connection;

    public AuthServiceTestFixture()
    {
        connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<AuthDbContext>()
            .UseSqlite(connection)
            .Options;
        DbContext = new AuthDbContext(options);
        DbContext.Database.EnsureCreated();

        Logger = new Mock<ILogger<AuthService>>();
        Service = new AuthService(
            DbContext,
            Logger.Object,
            new JwtTokenOptions(
                "test-signing-key-that-is-at-least-32-bytes",
                "test-issuer",
                "test-audience"));
    }

    public AuthDbContext DbContext { get; }
    public Mock<ILogger<AuthService>> Logger { get; }
    public AuthService Service { get; }

    public static ServerCallContext CreateCallContext(CancellationToken cancellationToken = default)
        => TestServerCallContext.Create(
            "test-method",
            "localhost",
            DateTime.UtcNow.AddMinutes(1),
            new Metadata(),
            cancellationToken,
            "ipv4:127.0.0.1:1234",
            null,
            null,
            _ => Task.CompletedTask,
            () => new WriteOptions(),
            _ => { });

    public async Task<User> CreateUserAsync(
        string email = "user@example.com",
        bool active = true,
        string password = "Password123!")
    {
        var role = await DbContext.Roles.SingleAsync(candidate => candidate.Id == 2);
        var userRole = new UserRole
        {
            RoleId = role.Id,
            Role = role,
            AssignedAt = DateTimeOffset.UtcNow
        };

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            Nombre = "Test User",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 4),
            Activo = active,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            UserRoles = [userRole]
        };
        userRole.User = user;

        DbContext.Users.Add(user);
        await DbContext.SaveChangesAsync();
        return user;
    }

    public static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public void Dispose()
    {
        DbContext.Dispose();
        connection.Dispose();
    }
}
