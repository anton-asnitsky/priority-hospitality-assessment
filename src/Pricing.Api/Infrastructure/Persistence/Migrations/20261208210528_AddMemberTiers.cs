using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pricing.Api.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-71: <c>MemberTiers</c>, the projection of <c>LoyaltyTierChanged</c> and <c>GuestErased</c> (a random guest id and a
    /// tier; an erased guest is a tombstone without a tier). pricing_app may SELECT, INSERT and UPDATE; no DELETE on
    /// purpose: an erasure keeps the tombstone so a late tier event cannot bring the member back.
    /// </summary>
    public partial class AddMemberTiers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MemberTiers",
                columns: table => new
                {
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Tier = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    StreamVersion = table.Column<int>(type: "integer", nullable: false),
                    Erased = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MemberTiers", x => x.GuestId);
                    table.CheckConstraint("CK_MemberTiers_Erased", "NOT \"Erased\" OR \"Tier\" IS NULL");
                    table.CheckConstraint("CK_MemberTiers_StreamVersion", "\"StreamVersion\" >= 1 OR (\"Erased\" AND \"StreamVersion\" = 0)");
                    table.CheckConstraint("CK_MemberTiers_Tier", "\"Tier\" IS NULL OR \"Tier\" IN ('Silver', 'Gold', 'Platinum')");
                });

            migrationBuilder.Sql("""GRANT SELECT, INSERT, UPDATE ON "MemberTiers" TO pricing_app;""");
        }

        /// <inheritdoc />
        /// <remarks>No REVOKE needed: DROP TABLE removes the grants made in Up.</remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MemberTiers");
        }
    }
}
