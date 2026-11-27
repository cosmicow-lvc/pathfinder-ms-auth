using System.Collections.Concurrent;
using System.Security.Cryptography;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using MsAuth.Grpc;

namespace ms_auth.Services;

public sealed class AuthService(ILogger<AuthService> logger) : MsAuth.Grpc.AuthService.AuthServiceBase
{
    private readonly ConcurrentDictionary<string, StoredUser> _users = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, StoredSession> _sessions = new(StringComparer.Ordinal);
    private readonly Role[] _roles =
    [
        new Role { Id = 1, Nombre = "user", Descripcion = "Usuario estándar" },
        new Role { Id = 2, Nombre = "admin", Descripcion = "Administrador" }
    ];

    public override Task<AuthResponse> Register(RegisterRequest request, ServerCallContext context)
    {
        ValidateEmail(request.Email);
        ValidatePassword(request.Password);

        if (string.IsNullOrWhiteSpace(request.Nombre))
        {
            throw InvalidArgument("El nombre es obligatorio.");
        }

        if (_users.Values.Any(user => user.Email.Equals(request.Email, StringComparison.OrdinalIgnoreCase)))
        {
            throw new RpcException(new Status(StatusCode.AlreadyExists, "El email ya está registrado."));
        }

        var user = new StoredUser(
            Guid.NewGuid().ToString("D"),
            request.Email.Trim(),
            request.Nombre.Trim(),
            HashPassword(request.Password),
            true,
            [_roles[0]],
            DateTime.UtcNow);

        if (!_users.TryAdd(user.Id, user))
        {
            throw new RpcException(new Status(StatusCode.Internal, "No se pudo crear el usuario."));
        }

        return Task.FromResult(CreateAuthResponse(user, context.CancellationToken));
    }

    public override Task<AuthResponse> Login(LoginRequest request, ServerCallContext context)
    {
        ValidateEmail(request.Email);

        var user = _users.Values.FirstOrDefault(candidate =>
            candidate.Email.Equals(request.Email, StringComparison.OrdinalIgnoreCase));

        if (user is null || !VerifyPassword(request.Password, user.PasswordHash))
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Credenciales inválidas."));
        }

        if (!user.Active)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "El usuario está inactivo."));
        }

        return Task.FromResult(CreateAuthResponse(user, context.CancellationToken));
    }

    public override Task<AuthResponse> RefreshToken(RefreshTokenRequest request, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Refresh token inválido."));
        }

        if (!_sessions.TryGetValue(request.RefreshToken, out var session) ||
            session.ExpiresAt <= DateTime.UtcNow)
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Refresh token expirado o revocado."));
        }

        if (!_users.TryGetValue(session.UserId, out var user))
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Usuario inexistente."));
        }

        _sessions.TryRemove(request.RefreshToken, out _);
        return Task.FromResult(CreateAuthResponse(user, context.CancellationToken));
    }

    public override Task<LogoutResponse> Logout(LogoutRequest request, ServerCallContext context)
    {
        var removed = _sessions.Values
            .Where(session => session.AccessToken == request.AccessToken)
            .Select(session => _sessions.TryRemove(session.RefreshToken, out _))
            .Any(removedSession => removedSession);

        return Task.FromResult(new LogoutResponse { Success = removed });
    }

    public override Task<ValidateTokenResponse> ValidateToken(ValidateTokenRequest request, ServerCallContext context)
    {
        var session = _sessions.Values.FirstOrDefault(candidate =>
            candidate.AccessToken == request.AccessToken);

        if (session is null)
        {
            return Task.FromResult(new ValidateTokenResponse
            {
                Valid = false,
                Reason = "revoked"
            });
        }

        if (session.ExpiresAt <= DateTime.UtcNow)
        {
            _sessions.TryRemove(session.RefreshToken, out _);
            return Task.FromResult(new ValidateTokenResponse
            {
                Valid = false,
                Reason = "expired"
            });
        }

        if (!_users.TryGetValue(session.UserId, out var user) || !user.Active)
        {
            return Task.FromResult(new ValidateTokenResponse
            {
                Valid = false,
                Reason = "revoked"
            });
        }

        return Task.FromResult(new ValidateTokenResponse
        {
            Valid = true,
            User = ToGrpcUser(user)
        });
    }

    public override Task<User> AssignRole(AssignRoleRequest request, ServerCallContext context)
    {
        if (!_users.TryGetValue(request.UserId, out var user))
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Usuario inexistente."));
        }

        var role = _roles.FirstOrDefault(candidate => candidate.Id == request.RoleId);
        if (role is null)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Rol inexistente."));
        }

        var roles = user.Roles
            .Append(role)
            .DistinctBy(candidate => candidate.Id)
            .ToArray();

        var updated = user with { Roles = roles };
        _users.TryUpdate(request.UserId, updated, user);

        logger.LogInformation("Assigned role {RoleId} to user {UserId}", request.RoleId, request.UserId);
        return Task.FromResult(ToGrpcUser(updated));
    }

    public override Task<ListRolesResponse> ListRoles(ListRolesRequest request, ServerCallContext context)
    {
        var response = new ListRolesResponse();
        response.Roles.AddRange(_roles.Select(role => new Role
        {
            Id = role.Id,
            Nombre = role.Nombre,
            Descripcion = role.Descripcion
        }));
        return Task.FromResult(response);
    }

    private AuthResponse CreateAuthResponse(StoredUser user, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var accessToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var refreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(48)).ToLowerInvariant();
        var expiresAt = DateTime.UtcNow.AddMinutes(15);

        _sessions[refreshToken] = new StoredSession(
            user.Id,
            accessToken,
            refreshToken,
            expiresAt);

        return new AuthResponse
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpiresAt = Timestamp.FromDateTime(expiresAt),
            User = ToGrpcUser(user)
        };
    }

    private static User ToGrpcUser(StoredUser user)
    {
        var response = new User
        {
            Id = user.Id,
            Email = user.Email,
            Nombre = user.Nombre,
            Activo = user.Active,
            CreatedAt = Timestamp.FromDateTime(DateTime.SpecifyKind(user.CreatedAt, DateTimeKind.Utc))
        };
        response.Roles.AddRange(user.Roles.Select(role => new Role
        {
            Id = role.Id,
            Nombre = role.Nombre,
            Descripcion = role.Descripcion
        }));
        return response;
    }

    private static void ValidateEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            throw InvalidArgument("Email inválido.");
        }
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            throw InvalidArgument("La contraseña debe tener al menos 8 caracteres.");
        }
    }

    private static RpcException InvalidArgument(string message) =>
        new(new Status(StatusCode.InvalidArgument, message));

    private static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);
        return $"{Convert.ToHexString(salt)}.{Convert.ToHexString(hash)}";
    }

    private static bool VerifyPassword(string password, string storedHash)
    {
        var parts = storedHash.Split('.', 2);
        if (parts.Length != 2)
        {
            return false;
        }

        var salt = Convert.FromHexString(parts[0]);
        var expectedHash = Convert.FromHexString(parts[1]);
        var actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, expectedHash.Length);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }

    private sealed record StoredUser(
        string Id,
        string Email,
        string Nombre,
        string PasswordHash,
        bool Active,
        Role[] Roles,
        DateTime CreatedAt);

    private sealed record StoredSession(
        string UserId,
        string AccessToken,
        string RefreshToken,
        DateTime ExpiresAt);
}
