using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-12: <c>public.available_rooms</c> (ADR 0018 rule 2). <c>LANGUAGE sql STABLE SECURITY INVOKER</c> with no
    /// <c>SET</c> clause so PostgreSQL inlines it; the overlap test repeats the exclusion constraint's expression and
    /// predicate (<c>daterange(..., '[)')</c>, <c>"Status" &lt;&gt; 'Cancelled'</c>) so its GiST index serves it.
    /// The body is a constant here (ADR 0018 rule 7): a later change is a new migration.
    /// </summary>
    public partial class AddAvailableRoomsFunction : Migration
    {
        private const string Signature = "public.available_rooms(integer, date, date)";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.available_rooms(p_hotel_id integer, p_check_in date, p_check_out date)
                RETURNS SETOF public."Rooms"
                LANGUAGE sql
                STABLE
                SECURITY INVOKER
                AS $fn$
                    SELECT r.*
                    FROM public."Rooms" AS r
                    WHERE r."HotelId" = p_hotel_id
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
            migrationBuilder.Sql($"REVOKE ALL ON FUNCTION {Signature} FROM PUBLIC;");
            migrationBuilder.Sql($"GRANT EXECUTE ON FUNCTION {Signature} TO booking_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"DROP FUNCTION IF EXISTS {Signature};");
        }
    }
}
