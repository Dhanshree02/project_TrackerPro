using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PMS.API.Modules.Customers.Models;

namespace PMS.API.Infrastructure.Persistence.Configurations;

public sealed class ClientManagerChangeRequestConfiguration : IEntityTypeConfiguration<ClientManagerChangeRequest>
{
    public void Configure(EntityTypeBuilder<ClientManagerChangeRequest> builder)
    {
        builder.ToTable("tbl_manager_change_requests", DbSchemas.Customer);

        builder.HasKey(x => x.Id);

        builder.Property(x => x.ClientName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.ClientCode).HasMaxLength(20);
        builder.Property(x => x.ManagerRole).HasMaxLength(50).IsRequired();
        builder.Property(x => x.OldManagerName).HasMaxLength(150);
        builder.Property(x => x.NewManagerName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.RequesterName).HasMaxLength(150).IsRequired();
        builder.Property(x => x.ReportingManagerName).HasMaxLength(150);
        builder.Property(x => x.ActionedByName).HasMaxLength(150);
        builder.Property(x => x.Status).HasMaxLength(30).IsRequired();
        builder.Property(x => x.RequestComment).HasMaxLength(1000);
        builder.Property(x => x.ActionComment).HasMaxLength(1000);
        builder.Property(x => x.CommentsJson).HasColumnType("text").IsRequired();
        builder.Property(x => x.HistoryJson).HasColumnType("text").IsRequired();

        builder.HasIndex(x => x.ClientId);
        builder.HasIndex(x => x.Status);
        builder.HasIndex(x => new { x.Status, x.CreatedAtUtc });

        builder.HasOne(x => x.Client)
            .WithMany()
            .HasForeignKey(x => x.ClientId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
