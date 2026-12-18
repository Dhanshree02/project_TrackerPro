using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PMS.API.Infrastructure.Persistence;

#nullable disable

namespace PMS.API.Migrations
{
    /// <summary>
    /// Enforces case-insensitive uniqueness on active customer names (<c>customer.tbl_clients.Name</c>).
    /// Guarded so pre-existing databases with legacy duplicate rows do not fail migration until cleaned up.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261218160000_EnsureClientNameUniqueIndex")]
    public partial class EnsureClientNameUniqueIndex : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1
                        FROM customer.tbl_clients
                        WHERE "DeletedAtUtc" IS NULL
                        GROUP BY lower(btrim("Name"))
                        HAVING COUNT(*) > 1
                    ) THEN
                        CREATE UNIQUE INDEX IF NOT EXISTS "IX_tbl_clients_Name_UniqueActive"
                            ON customer.tbl_clients (lower(btrim("Name")))
                            WHERE "DeletedAtUtc" IS NULL;
                    END IF;
                END $$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP INDEX IF EXISTS customer."IX_tbl_clients_Name_UniqueActive";
                """);
        }
    }
}

