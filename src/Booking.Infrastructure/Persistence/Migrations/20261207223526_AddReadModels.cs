using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-55 (B-22, ADR 0007): the CQRS read models in their own <c>read</c> schema, kept by the inline projection in
    /// the save that changes a booking. The backfill derives them from <c>Bookings</c> (the F-54 baseline makes the
    /// event store replay to the same rows; <c>ReadModelRebuilder</c> can rebuild them from the events at any time).
    /// <c>public.available_rooms</c> now probes the occupancy read model; the overlap guarantee stays the exclusion
    /// constraint on <c>Bookings</c> (ADR 0005), and the occupancy key is a second guard.
    /// </summary>
    public partial class AddReadModels : Migration
    {

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "read");

            migrationBuilder.CreateTable(
                name: "GuestBookingHistory",
                schema: "read",
                columns: table => new
                {
                    BookingId = table.Column<Guid>(type: "uuid", nullable: false),
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    HotelId = table.Column<int>(type: "integer", nullable: false),
                    RoomNumber = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    RoomType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CheckIn = table.Column<DateOnly>(type: "date", nullable: false),
                    CheckOut = table.Column<DateOnly>(type: "date", nullable: false),
                    Nights = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuestBookingHistory", x => x.BookingId);
                    table.CheckConstraint("CK_GuestBookingHistory_Nights", "\"Nights\" >= 1");
                    table.CheckConstraint("CK_GuestBookingHistory_Status", "\"Status\" IN ('Confirmed', 'Cancelled', 'CheckedIn', 'CheckedOut')");
                    table.ForeignKey(
                        name: "FK_GuestBookingHistory_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RoomNightOccupancy",
                schema: "read",
                columns: table => new
                {
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    Night = table.Column<DateOnly>(type: "date", nullable: false),
                    BookingId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomNightOccupancy", x => new { x.RoomId, x.Night });
                    table.ForeignKey(
                        name: "FK_RoomNightOccupancy_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuestBookingHistory_GuestId_CheckIn_BookingId",
                schema: "read",
                table: "GuestBookingHistory",
                columns: new[] { "GuestId", "CheckIn", "BookingId" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_GuestBookingHistory_GuestId_Status_CheckIn_BookingId",
                schema: "read",
                table: "GuestBookingHistory",
                columns: new[] { "GuestId", "Status", "CheckIn", "BookingId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_RoomNightOccupancy_BookingId",
                schema: "read",
                table: "RoomNightOccupancy",
                column: "BookingId");

            // The migrator owns the schema; the runtime role may only reach the granted tables in it (ADR 0018).
            migrationBuilder.Sql("""
                REVOKE ALL ON SCHEMA read FROM PUBLIC;
                GRANT USAGE ON SCHEMA read TO booking_app;
                GRANT SELECT, INSERT, UPDATE ON read."GuestBookingHistory" TO booking_app;
                GRANT SELECT, INSERT, DELETE ON read."RoomNightOccupancy" TO booking_app;
                """);

            // Backfill: one history row per booking, one occupancy row per night of a non-cancelled booking.
            migrationBuilder.Sql("""
                INSERT INTO read."GuestBookingHistory"
                  ("BookingId", "GuestId", "RoomId", "HotelId", "RoomNumber", "RoomType", "CheckIn", "CheckOut", "Nights",
                   "Status", "TotalAmount", "CreatedAt", "UpdatedAt")
                SELECT b."Id", b."GuestId", b."RoomId", b."HotelId", r."RoomNumber", r."RoomType", b."CheckIn", b."CheckOut",
                       b."CheckOut" - b."CheckIn", b."Status", b."TotalAmount", b."CreatedAt", b."UpdatedAt"
                FROM public."Bookings" b
                JOIN public."Rooms" r ON r."Id" = b."RoomId";

                INSERT INTO read."RoomNightOccupancy" ("RoomId", "Night", "BookingId")
                SELECT b."RoomId", b."CheckIn" + n.i, b."Id"
                FROM public."Bookings" b
                CROSS JOIN LATERAL generate_series(0, b."CheckOut" - b."CheckIn" - 1) AS n(i)
                WHERE b."Status" <> 'Cancelled';
                """);

            // Same signature, result and rights; only the probe moves to the read model (ADR 0018 rule 7: a body
            // change is a new migration). Still LANGUAGE sql STABLE SECURITY INVOKER without SET, so it is inlined;
            // the (RoomId, Night) key serves the range probe.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.available_rooms(p_hotel_id integer, p_check_in date, p_check_out date)
                RETURNS SETOF public."Rooms"
                LANGUAGE sql
                STABLE
                SECURITY INVOKER
                AS $fn$
                    SELECT r.*
                    FROM public."Rooms" AS r
                    WHERE p_check_in < p_check_out
                      AND r."HotelId" = p_hotel_id
                      AND r."Status" = 'Active'
                      AND NOT EXISTS (
                          SELECT 1
                          FROM read."RoomNightOccupancy" AS o
                          WHERE o."RoomId" = r."Id"
                            AND o."Night" >= p_check_in
                            AND o."Night" < p_check_out
                      )
                $fn$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to the F-12 body over Bookings before the read model goes (grants on the function are kept).
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.available_rooms(p_hotel_id integer, p_check_in date, p_check_out date)
                RETURNS SETOF public."Rooms"
                LANGUAGE sql
                STABLE
                SECURITY INVOKER
                AS $fn$
                    SELECT r.*
                    FROM public."Rooms" AS r
                    WHERE p_check_in < p_check_out
                      AND r."HotelId" = p_hotel_id
                      AND r."Status" = 'Active'
                      AND NOT EXISTS (
                          SELECT 1
                          FROM public."Bookings" AS b
                          WHERE b."RoomId" = r."Id"
                            AND b."Status" <> 'Cancelled'
                            AND daterange(b."CheckIn", b."CheckOut", '[)') && daterange(p_check_in, p_check_out, '[)')
                      )
                $fn$;
                """);

            migrationBuilder.DropTable(
                name: "GuestBookingHistory",
                schema: "read");

            migrationBuilder.DropTable(
                name: "RoomNightOccupancy",
                schema: "read");

            // Derived data only: a rebuild restores it from BookingEvents after the next Up.
            migrationBuilder.Sql("DROP SCHEMA read;");
        }
    }
}
