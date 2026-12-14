using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PMS.API.Modules.Audit.Models;
using PMS.API.Modules.Users.Models;

namespace PMS.API.Infrastructure.Persistence.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("tbl_users", DbSchemas.Auth);

        builder.HasKey(u => u.Id);
        builder.HasIndex(u => u.Email).IsUnique();
        builder.HasIndex(u => u.EmployeeId).IsUnique();

        builder.Property(u => u.Email).HasMaxLength(255).IsRequired();
        builder.Property(u => u.Name).HasMaxLength(255).IsRequired();
        builder.Property(u => u.EmployeeId).HasMaxLength(20).IsRequired();
        builder.Property(u => u.PasswordHash).HasMaxLength(255).IsRequired(false);

        builder.HasOne(u => u.Role)
            .WithMany(r => r.Users)
            .HasForeignKey(u => u.RoleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("tbl_roles", DbSchemas.Auth);

        builder.HasKey(r => r.Id);
        builder.HasIndex(r => r.Name).IsUnique();
        builder.Property(r => r.Name).HasMaxLength(50).IsRequired();
        builder.Property(r => r.DisplayName).HasMaxLength(100).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(500);
    }
}

public sealed class RolePermissionAuditConfiguration : IEntityTypeConfiguration<RolePermissionAudit>
{
    public void Configure(EntityTypeBuilder<RolePermissionAudit> builder)
    {
        builder.ToTable("log_role_permission_audits", DbSchemas.Auth);

        builder.HasKey(a => a.Id);
        builder.HasIndex(a => a.RoleId);
        builder.HasIndex(a => a.CreatedAtUtc);

        builder.Property(a => a.RoleName).HasMaxLength(100).IsRequired();
        builder.Property(a => a.ModuleKey).HasMaxLength(100).IsRequired();
        builder.Property(a => a.ModuleLabel).HasMaxLength(100).IsRequired();
        builder.Property(a => a.SubmoduleKey).HasMaxLength(100);
        builder.Property(a => a.SubmoduleLabel).HasMaxLength(100);
        builder.Property(a => a.PermissionKey).HasMaxLength(150).IsRequired();
        builder.Property(a => a.ActionLabel).HasMaxLength(100).IsRequired();
        builder.Property(a => a.ChangeType).HasMaxLength(20).IsRequired();
        builder.Property(a => a.PreviousValue).HasMaxLength(50).IsRequired();
        builder.Property(a => a.NewValue).HasMaxLength(50).IsRequired();
        builder.Property(a => a.ChangedByName).HasMaxLength(255);

        builder.HasOne(a => a.Role)
            .WithMany()
            .HasForeignKey(a => a.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("tbl_refresh_tokens", DbSchemas.Auth);

        builder.HasKey(t => t.Id);
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.Property(t => t.TokenHash).HasMaxLength(255).IsRequired();

        builder.HasOne(t => t.User)
            .WithMany(u => u.RefreshTokens)
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.ToTable("tbl_role_permissions", DbSchemas.Auth);

        builder.HasKey(p => p.Id);
        builder.HasIndex(p => new { p.RoleId, p.ItemId }).IsUnique();
        builder.HasIndex(p => p.RoleId);
        builder.HasIndex(p => p.ItemId);

        builder.Property(p => p.ItemType).HasMaxLength(20).IsRequired();
        builder.Property(p => p.CanView).HasDefaultValue((short)0);
        builder.Property(p => p.CanManage).HasDefaultValue((short)0);
        builder.Property(p => p.DefaultCanView).HasDefaultValue((short)0);
        builder.Property(p => p.DefaultCanManage).HasDefaultValue((short)0);

        builder.HasOne(p => p.Role)
            .WithMany()
            .HasForeignKey(p => p.RoleId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ModuleActivityLogConfiguration : IEntityTypeConfiguration<ModuleActivityLog>
{
    public void Configure(EntityTypeBuilder<ModuleActivityLog> builder)
    {
        builder.ToTable("log_module_activity", DbSchemas.Auth);

        builder.HasKey(a => a.Id);
        builder.HasIndex(a => new { a.Module, a.CreatedAtUtc });
        builder.HasIndex(a => new { a.Module, a.EntityId, a.CreatedAtUtc });

        builder.Property(a => a.Module).HasMaxLength(50).IsRequired();
        builder.Property(a => a.EntityType).HasMaxLength(80).IsRequired();
        builder.Property(a => a.EntityId).HasMaxLength(120);
        builder.Property(a => a.EntityName).HasMaxLength(255);
        builder.Property(a => a.Action).HasMaxLength(50).IsRequired();
        builder.Property(a => a.PerformedByName).HasMaxLength(255).IsRequired();
        builder.Property(a => a.PerformedByEmail).HasMaxLength(255).IsRequired();
    }
}

