using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notification.Worker.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-52: database <c>notification</c> (services.md 6.3). <c>Notifications</c> is the send log, keyed by the source
    /// event (unique, idempotency) and holding ids only, no e-mail address or text (T-17); <c>ProcessedMessages</c> is
    /// the inbox (ADR 0006). notification_app may SELECT and INSERT both, and DELETE inbox rows (30-day purge); no
    /// UPDATE anywhere. Deleting a guest's log rows (GuestErased, F-62) gets its grant with that feature.
    /// </summary>
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BookingId = table.Column<Guid>(type: "uuid", nullable: false),
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Languages = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notifications", x => x.Id);
                    table.CheckConstraint("CK_Notifications_Kind", "\"Kind\" IN ('Confirmation', 'Change', 'Cancellation')");
                    table.CheckConstraint("CK_Notifications_Languages", "\"Languages\" ~ '^[a-z]{2}(,[a-z]{2})*$'");
                    table.CheckConstraint("CK_Notifications_Outcome", "\"Outcome\" IN ('Sent', 'SkippedGuestNotFound')");
                });

            migrationBuilder.CreateTable(
                name: "ProcessedMessages",
                columns: table => new
                {
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Consumer = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessedMessages", x => new { x.EventId, x.Consumer });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_BookingId",
                table: "Notifications",
                column: "BookingId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_GuestId",
                table: "Notifications",
                column: "GuestId");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_SourceEventId",
                table: "Notifications",
                column: "SourceEventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcessedMessages_ProcessedAt",
                table: "ProcessedMessages",
                column: "ProcessedAt");

            migrationBuilder.Sql("""GRANT SELECT, INSERT ON "Notifications" TO notification_app;""");
            migrationBuilder.Sql("""GRANT SELECT, INSERT, DELETE ON "ProcessedMessages" TO notification_app;""");
            migrationBuilder.Sql("""ALTER TABLE "ProcessedMessages" SET (autovacuum_vacuum_scale_factor = 0.05);""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Notifications");

            migrationBuilder.DropTable(
                name: "ProcessedMessages");
        }
    }
}
