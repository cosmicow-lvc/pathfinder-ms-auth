namespace ms_auth.Entities;

public sealed class User
{
    public Guid Id { get; set; }
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public required string Nombre { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<UserSession> Sessions { get; set; } = [];
    public ICollection<UserRole> UserRoles { get; set; } = [];
}
