using Microsoft.EntityFrameworkCore;
using ms_auth.Entities;

namespace ms_auth.Data;

public sealed class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> RolesUsers => Set<UserRole>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("users");
            entity.HasKey(user => user.Id);
            entity.Property(user => user.Email).IsRequired().HasMaxLength(255);
            entity.Property(user => user.PasswordHash).IsRequired().HasMaxLength(255);
            entity.Property(user => user.Nombre).IsRequired().HasMaxLength(255);
            entity.Property(user => user.UpdatedAt).HasDefaultValueSql("now()");
            entity.Property(user => user.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(user => user.Email).IsUnique();

            entity.HasMany(user => user.Sessions)
                .WithOne(session => session.User)
                .HasForeignKey(session => session.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(user => user.UserRoles)
                .WithOne(userRole => userRole.User)
                .HasForeignKey(userRole => userRole.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserSession>(entity =>
        {
            entity.ToTable("sessions");
            entity.HasKey(session => session.Id);
            entity.Property(session => session.UserAgent).IsRequired().HasMaxLength(255);
            entity.Property(session => session.TokenHash).IsRequired().HasMaxLength(255);
            entity.Property(session => session.RefreshTokenHash).HasMaxLength(64);
            entity.Property(session => session.ExpiresAt).IsRequired();
            entity.Property(session => session.RefreshExpiresAt);
            entity.Property(session => session.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(session => session.TokenHash).IsUnique();
            entity.HasIndex(session => session.RefreshTokenHash).IsUnique();
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("roles");
            entity.HasKey(role => role.Id);
            entity.Property(role => role.Nombre).IsRequired().HasMaxLength(100);
            entity.Property(role => role.Description).IsRequired().HasMaxLength(255);
            entity.Property(role => role.UpdatedAt).HasDefaultValueSql("now()");
            entity.Property(role => role.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(role => role.Nombre).IsUnique();

            entity.HasMany(role => role.UserRoles)
                .WithOne(userRole => userRole.Role)
                .HasForeignKey(userRole => userRole.RoleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasData(
                new
                {
                    Id = 1,
                    Nombre = "admin",
                    Description = "Administrador del sistema",
                    UpdatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
                    CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
                },
                new
                {
                    Id = 2,
                    Nombre = "user",
                    Description = "Usuario estándar",
                    UpdatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
                    CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
                });
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("roles_users");
            entity.HasKey(userRole => new { userRole.UserId, userRole.RoleId });
            entity.Property(userRole => userRole.AssignedAt).HasDefaultValueSql("now()");
        });
    }
}
