namespace ms_auth.Entities;

public sealed class Role
{
    public int Id { get; set; }
    public required string Nombre { get; set; }
    public required string Description { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = [];
}
