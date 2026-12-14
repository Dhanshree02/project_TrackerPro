using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PMS.API.Modules.Resources.Models;

namespace PMS.API.Infrastructure.Persistence.Configurations;

public sealed class ReportingHierarchyConfiguration : IEntityTypeConfiguration<MstReportingHierarchy>
{
    public void Configure(EntityTypeBuilder<MstReportingHierarchy> builder)
    {
        builder.ToTable("mst_reporting_hierarchy", DbSchemas.Master);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.RoleKey).HasMaxLength(80).IsRequired();
        builder.Property(x => x.MatchType).HasMaxLength(30).IsRequired();
        builder.Property(x => x.DisplayName).HasMaxLength(120).IsRequired();
        builder.Property(x => x.AllowedManagerRoles).HasMaxLength(500).IsRequired();
        builder.Property(x => x.Scope).HasMaxLength(60).IsRequired();
        builder.HasIndex(x => x.RoleKey)
            .IsUnique()
            .HasFilter("\"DeletedAtUtc\" IS NULL");
    }
}

