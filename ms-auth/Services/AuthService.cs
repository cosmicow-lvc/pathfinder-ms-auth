using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Security.Claims;
using System.Globalization;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ms_auth.Data;
using ms_auth.Entities;
using MsAuth.Grpc;
using Npgsql;
using System.IdentityModel.Tokens.Jwt;
using UserEntity = ms_auth.Entities.User;
using GrpcRole = MsAuth.Grpc.Role;

namespace ms_auth.Services;

public sealed class AuthService(
    AuthDbContext dbContext,
    ILogger<AuthService> logger,
    JwtTokenOptions jwtOptions) : MsAuth.Grpc.AuthService.AuthServiceBase
{
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(7);

    public override async Task<AuthResponse> Register(RegisterRequest request, ServerCallContext context)
    {
        var email = NormalizeAndValidateEmail(request.Email);
        ValidatePassword(request.Password);

        if (string.IsNullOrWhiteSpace(request.Nombre) || request.Nombre.Trim().Length > 255)
        {
            throw InvalidArgument("El nombre es obligatorio y no puede superar 255 caracteres.");
        }

        if (await dbContext.Users.AnyAsync(user => user.Email == email, context.CancellationToken))
        {
            throw EmailAlreadyExists();
        }

        var defaultRole = await dbContext.Roles.SingleOrDefaultAsync(
            role => role.Id == 2,
            context.CancellationToken);
        if (defaultRole is null)
        {
            throw new RpcException(new Status(StatusCode.Internal, "No está configurado el rol de usuario."));
        }

        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            Email = email,
            Nombre = request.Nombre.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password, workFactor: 12),
            Activo = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            UserRoles =
            [
                new UserRole
                {
                    Role = defaultRole,
                    RoleId = defaultRole.Id,
                    AssignedAt = DateTimeOffset.UtcNow
                }
            ]
        };

        dbContext.Users.Add(user);
        try
        {
            await dbContext.SaveChangesAsync(context.CancellationToken);
        }
        catch (DbUpdateException exception) when (IsEmailUniqueViolation(exception))
        {
            throw EmailAlreadyExists();
        }

        return await CreateAuthResponse(user, string.Empty, context.CancellationToken);
    }

    public override async Task<AuthResponse> Login(LoginRequest request, ServerCallContext context)
    {
        var email = NormalizeAndValidateEmail(request.Email);
        var user = await dbContext.Users
            .Include(candidate => candidate.UserRoles)
            .ThenInclude(userRole => userRole.Role)
            .SingleOrDefaultAsync(candidate => candidate.Email == email, context.CancellationToken);

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Credenciales inválidas."));
        }

        if (!user.Activo)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "El usuario está inactivo."));
        }

        return await CreateAuthResponse(user, request.UserAgent, context.CancellationToken);
    }

    public override async Task<AuthResponse> RefreshToken(
        RefreshTokenRequest request,
        ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Refresh token inválido."));
        }

        var session = await dbContext.Sessions
            .Include(candidate => candidate.User)
            .ThenInclude(user => user.UserRoles)
            .ThenInclude(userRole => userRole.Role)
            .SingleOrDefaultAsync(
                candidate => candidate.RefreshTokenHash == HashToken(request.RefreshToken),
                context.CancellationToken);

        if (session is null ||
            session.RefreshExpiresAt is null ||
            session.RefreshExpiresAt <= DateTimeOffset.UtcNow)
        {
            if (session is not null)
            {
                dbContext.Sessions.Remove(session);
                await dbContext.SaveChangesAsync(context.CancellationToken);
            }

            throw new RpcException(new Status(StatusCode.Unauthenticated, "Refresh token expirado o revocado."));
        }

        if (!session.User.Activo)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "El usuario está inactivo."));
        }

        var user = session.User;
        var userAgent = session.UserAgent;
        dbContext.Sessions.Remove(session);
        await dbContext.SaveChangesAsync(context.CancellationToken);

        return await CreateAuthResponse(user, userAgent, context.CancellationToken);
    }

    public override async Task<LogoutResponse> Logout(LogoutRequest request, ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.AccessToken))
        {
            return new LogoutResponse { Success = false };
        }

        var session = await dbContext.Sessions.SingleOrDefaultAsync(
            candidate => candidate.TokenHash == HashToken(request.AccessToken),
            context.CancellationToken);
        if (session is null)
        {
            return new LogoutResponse { Success = false };
        }

        dbContext.Sessions.Remove(session);
        await dbContext.SaveChangesAsync(context.CancellationToken);
        return new LogoutResponse { Success = true };
    }

    public override async Task<ValidateTokenResponse> ValidateToken(
        ValidateTokenRequest request,
        ServerCallContext context)
    {
        if (string.IsNullOrWhiteSpace(request.AccessToken))
        {
            return InvalidTokenResponse("malformed");
        }

        var session = await dbContext.Sessions
            .Include(candidate => candidate.User)
            .ThenInclude(user => user.UserRoles)
            .ThenInclude(userRole => userRole.Role)
            .SingleOrDefaultAsync(
                candidate => candidate.TokenHash == HashToken(request.AccessToken),
                context.CancellationToken);

        if (session is null)
        {
            return InvalidTokenResponse("revoked");
        }

        if (session.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            dbContext.Sessions.Remove(session);
            await dbContext.SaveChangesAsync(context.CancellationToken);
            return InvalidTokenResponse("expired");
        }

        if (!session.User.Activo)
        {
            return InvalidTokenResponse("revoked");
        }

        return new ValidateTokenResponse
        {
            Valid = true,
            User = ToGrpcUser(session.User)
        };
    }

    public override async Task<MsAuth.Grpc.User> AssignRole(AssignRoleRequest request, ServerCallContext context)
    {
        if (!Guid.TryParse(request.UserId, out var userId))
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Usuario inexistente."));
        }

        var user = await dbContext.Users
            .Include(candidate => candidate.UserRoles)
            .ThenInclude(userRole => userRole.Role)
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, context.CancellationToken);
        if (user is null)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Usuario inexistente."));
        }

        var role = await dbContext.Roles.SingleOrDefaultAsync(
            candidate => candidate.Id == request.RoleId,
            context.CancellationToken);
        if (role is null)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Rol inexistente."));
        }

        if (user.UserRoles.All(userRole => userRole.RoleId != role.Id))
        {
            user.UserRoles.Add(new UserRole
            {
                UserId = user.Id,
                RoleId = role.Id,
                Role = role,
                AssignedAt = DateTimeOffset.UtcNow
            });
            await dbContext.SaveChangesAsync(context.CancellationToken);
        }

        logger.LogInformation("Assigned role {RoleId} to user {UserId}", request.RoleId, request.UserId);
        return ToGrpcUser(user);
    }

    public override async Task<ListRolesResponse> ListRoles(ListRolesRequest request, ServerCallContext context)
    {
        var roles = await dbContext.Roles
            .OrderBy(role => role.Id)
            .ToListAsync(context.CancellationToken);
        var response = new ListRolesResponse();
        response.Roles.AddRange(roles.Select(role => new GrpcRole
        {
            Id = role.Id,
            Nombre = role.Nombre,
            Descripcion = role.Description
        }));
        return response;
    }

    private async Task<AuthResponse> CreateAuthResponse(
        UserEntity user,
        string userAgent,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.Add(AccessTokenLifetime);
        var refreshExpiresAt = now.Add(RefreshTokenLifetime);
        var refreshToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(48)).ToLowerInvariant();
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString("D")),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Iat, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)
        };
        claims.AddRange(user.UserRoles.Select(userRole => new Claim(ClaimTypes.Role, userRole.Role.Nombre)));

        var signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(
            issuer: jwtOptions.Issuer,
            audience: jwtOptions.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: signingCredentials);
        var accessToken = new JwtSecurityTokenHandler().WriteToken(jwt);

        dbContext.Sessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            UserAgent = userAgent.Length <= 255 ? userAgent : userAgent[..255],
            TokenHash = HashToken(accessToken),
            RefreshTokenHash = HashToken(refreshToken),
            ExpiresAt = expiresAt,
            RefreshExpiresAt = refreshExpiresAt,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        return new AuthResponse
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpiresAt = Timestamp.FromDateTime(expiresAt.UtcDateTime),
            User = ToGrpcUser(user)
        };
    }

    private static MsAuth.Grpc.User ToGrpcUser(UserEntity user)
    {
        var response = new MsAuth.Grpc.User
        {
            Id = user.Id.ToString("D"),
            Email = user.Email,
            Nombre = user.Nombre,
            Activo = user.Activo,
            CreatedAt = Timestamp.FromDateTime(user.CreatedAt.UtcDateTime)
        };
        response.Roles.AddRange(user.UserRoles.Select(userRole => new GrpcRole
        {
            Id = userRole.Role.Id,
            Nombre = userRole.Role.Nombre,
            Descripcion = userRole.Role.Description
        }));
        return response;
    }

    private static string NormalizeAndValidateEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw InvalidArgument("Email inválido.");
        }

        var normalizedEmail = email.Trim();
        try
        {
            var parsedEmail = new MailAddress(normalizedEmail);
            if (normalizedEmail.Length > 255 ||
                !parsedEmail.Address.Equals(normalizedEmail, StringComparison.OrdinalIgnoreCase) ||
                !parsedEmail.Host.Contains('.'))
            {
                throw InvalidArgument("Email inválido.");
            }
        }
        catch (FormatException)
        {
            throw InvalidArgument("Email inválido.");
        }

        return normalizedEmail.ToLowerInvariant();
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) ||
            password.Length < 8 ||
            Encoding.UTF8.GetByteCount(password) > 72)
        {
            throw InvalidArgument("La contraseña debe tener entre 8 caracteres y 72 bytes UTF-8.");
        }
    }

    private static bool IsEmailUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_users_Email"
        };

    private static RpcException EmailAlreadyExists() =>
        new(new Status(StatusCode.AlreadyExists, "El email ya está registrado."));

    private static ValidateTokenResponse InvalidTokenResponse(string reason) =>
        new() { Valid = false, Reason = reason };

    private static RpcException InvalidArgument(string message) =>
        new(new Status(StatusCode.InvalidArgument, message));

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
