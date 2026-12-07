using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-54 / ADR 0007 (option A, hybrid): the append-only event store <c>BookingEvents</c>, written in the same
    /// transaction as <c>Bookings</c>, and <c>AuditLog.EventId</c> linking each new audit row to its event.
    /// <list type="bullet">
    /// <item>booking_app may INSERT and SELECT only (plus the identity sequence); a trigger rejects UPDATE, DELETE and
    /// TRUNCATE for every role, the owner included (T-32), like the AuditLog's.</item>
    /// <item>Baseline: one <c>BookingImported</c> event (full state) per existing booking, so every stream replays. Its
    /// version is the number of events already published for the booking (its AuditLog rows, the rule booking-api used
    /// before F-54), not 1: consumers drop events whose stream version is not newer (pricing-api), so the next event
    /// must continue that numbering. Legacy AuditLog rows are not rewritten and keep <c>EventId</c> null.</item>
    /// <item>Adding a nullable column and new tables does not rewrite AuditLog; the baseline insert reads Bookings once.</item>
    /// </list>
    /// </summary>
    public partial class AddEventStore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EventId",
                table: "AuditLog",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BookingEvents",
                columns: table => new
                {
                    GlobalPosition = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    StreamId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StreamVersion = table.Column<int>(type: "integer", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EventVersion = table.Column<int>(type: "integer", nullable: false),
                    Data = table.Column<string>(type: "jsonb", nullable: false),
                    Metadata = table.Column<string>(type: "jsonb", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookingEvents", x => x.GlobalPosition);
                    table.CheckConstraint("CK_BookingEvents_EventVersion", "\"EventVersion\" >= 1");
                    table.CheckConstraint("CK_BookingEvents_StreamVersion", "\"StreamVersion\" >= 1");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_EventId",
                table: "AuditLog",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookingEvents_EventId",
                table: "BookingEvents",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookingEvents_StreamId_StreamVersion",
                table: "BookingEvents",
                columns: new[] { "StreamId", "StreamVersion" },
                unique: true);

            // T-32: append-only for every role, as for AuditLog.
            migrationBuilder.Sql("""
                CREATE FUNCTION public.booking_events_reject_change() RETURNS trigger
                  LANGUAGE plpgsql
                  SECURITY INVOKER
                  SET search_path = pg_catalog, pg_temp
                AS $fn$
                BEGIN
                  RAISE EXCEPTION 'BookingEvents is append-only (% rejected)', TG_OP
                    USING ERRCODE = 'insufficient_privilege';
                END;
                $fn$;
                REVOKE ALL ON FUNCTION public.booking_events_reject_change() FROM PUBLIC;

                CREATE TRIGGER "TR_BookingEvents_AppendOnly"
                  BEFORE UPDATE OR DELETE ON "BookingEvents"
                  FOR EACH ROW EXECUTE FUNCTION public.booking_events_reject_change();
                CREATE TRIGGER "TR_BookingEvents_NoTruncate"
                  BEFORE TRUNCATE ON "BookingEvents"
                  FOR EACH STATEMENT EXECUTE FUNCTION public.booking_events_reject_change();
                """);

            // Baseline streams for bookings made before the event store (JSON names of BookingImported, camelCase).
            // The version continues the integration events already published for the booking (one per audit row,
            // F-52), so consumers that drop non-newer versions accept the next change (ADR 0007, F-54 note).
            // OccurredAt is the instant of the captured state; the import time goes into the metadata.
            migrationBuilder.Sql("""
                INSERT INTO "BookingEvents" ("StreamId", "StreamVersion", "EventId", "EventType", "EventVersion", "Data", "Metadata", "OccurredAt")
                SELECT 'booking-' || b."Id",
                       GREATEST((SELECT count(*) FROM "AuditLog" a WHERE a."EntityType" = 'Booking' AND a."EntityId" = b."Id"::text), 1),
                       gen_random_uuid(),
                       'BookingImported',
                       1,
                       jsonb_build_object(
                         'bookingId', b."Id", 'guestId', b."GuestId", 'roomId', b."RoomId", 'hotelId', b."HotelId",
                         'checkIn', b."CheckIn", 'checkOut', b."CheckOut", 'status', b."Status", 'totalAmount', b."TotalAmount",
                         'priceSource', b."PriceSource", 'createdAt', b."CreatedAt", 'updatedAt', b."UpdatedAt"),
                       jsonb_build_object('importedBy', 'AddEventStore', 'importedAt', now()),
                       b."UpdatedAt"
                FROM "Bookings" b
                ORDER BY b."CreatedAt", b."Id";
                """);

            // ADR 0018 grant matrix (asserted by GrantMatrixTests): append and read only.
            migrationBuilder.Sql("""
                GRANT SELECT, INSERT ON "BookingEvents" TO booking_app;
                GRANT USAGE ON SEQUENCE "BookingEvents_GlobalPosition_seq" TO booking_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The triggers and grants go with the table; then the function.
            // Dropping BookingEvents discards the event history and cannot be undone: in any shared environment take
            // `pg_dump --table='"BookingEvents"'` first (docs/architecture/deployment.md, Migrations).
            migrationBuilder.DropTable(
                name: "BookingEvents");

            migrationBuilder.Sql("DROP FUNCTION public.booking_events_reject_change();");

            migrationBuilder.DropIndex(
                name: "IX_AuditLog_EventId",
                table: "AuditLog");

            migrationBuilder.DropColumn(
                name: "EventId",
                table: "AuditLog");
        }
    }
}
