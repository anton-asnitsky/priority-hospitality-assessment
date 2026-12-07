using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-52 / D-08: <c>Idempotency-Key</c> on <c>POST /api/bookings</c> (services.md 8.2). One row per user and key, written
    /// in the booking's transaction and kept 24 h. booking_app may SELECT, INSERT and DELETE (expired keys only, by the
    /// clean-up job); no UPDATE: a stored response never changes. Insert/delete-heavy, so vacuumed early.
    /// </summary>
    public partial class AddIdempotencyKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IdempotencyKeys",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestHash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ResponseStatus = table.Column<int>(type: "integer", nullable: false),
                    ResponseBody = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdempotencyKeys", x => new { x.UserId, x.Key });
                    table.CheckConstraint("CK_IdempotencyKeys_Lifetime", "\"ExpiresAt\" > \"CreatedAt\"");
                    table.CheckConstraint("CK_IdempotencyKeys_RequestHash", "\"RequestHash\" ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("CK_IdempotencyKeys_ResponseStatus", "\"ResponseStatus\" BETWEEN 200 AND 299");
                });

            migrationBuilder.CreateIndex(
                name: "IX_IdempotencyKeys_ExpiresAt",
                table: "IdempotencyKeys",
                column: "ExpiresAt");

            migrationBuilder.Sql("""GRANT SELECT, INSERT, DELETE ON "IdempotencyKeys" TO booking_app;""");
            migrationBuilder.Sql("""ALTER TABLE "IdempotencyKeys" SET (autovacuum_vacuum_scale_factor = 0.05);""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IdempotencyKeys");
        }
    }
}
