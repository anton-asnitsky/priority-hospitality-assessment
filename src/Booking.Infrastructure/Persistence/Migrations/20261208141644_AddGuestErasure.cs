using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-62 (ADR 0015): <c>Guests.ErasedAt</c> plus a check that an erased row holds no personal data, and the
    /// <c>ErasedGuests</c> tombstone table (re-applied after a restore; the token deny-list). booking_app keeps
    /// SELECT, INSERT, UPDATE on Guests and gets SELECT, INSERT on the tombstones: no UPDATE or DELETE, an erasure
    /// is never undone.
    /// </summary>
    public partial class AddGuestErasure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ErasedAt",
                table: "Guests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ErasedGuests",
                columns: table => new
                {
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    ErasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ErasedGuests", x => x.GuestId);
                });

            migrationBuilder.UpdateData(
                table: "Guests",
                keyColumn: "Id",
                keyValue: new Guid("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3"),
                column: "ErasedAt",
                value: null);

            migrationBuilder.UpdateData(
                table: "Guests",
                keyColumn: "Id",
                keyValue: new Guid("0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f"),
                column: "ErasedAt",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Guests_Erased_Anonymised",
                table: "Guests",
                sql: "\"ErasedAt\" IS NULL OR (\"FirstName\" = 'Erased' AND \"LastName\" = 'Guest' AND \"Phone\" = '' AND \"Email\" = 'erased+' || replace(\"Id\"::text, '-', '') || '@invalid.local')");

            migrationBuilder.Sql("""GRANT SELECT, INSERT ON "ErasedGuests" TO booking_app;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Erasures cannot be undone and their tombstones are re-applied after a restore: refuse to drop them.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "ErasedGuests") THEN
                        RAISE EXCEPTION 'ErasedGuests holds tombstones; export them before rolling back F-62';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "ErasedGuests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Guests_Erased_Anonymised",
                table: "Guests");

            migrationBuilder.DropColumn(
                name: "ErasedAt",
                table: "Guests");
        }
    }
}
