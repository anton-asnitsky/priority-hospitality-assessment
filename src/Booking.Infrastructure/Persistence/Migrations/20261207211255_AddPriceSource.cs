using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-53 / ADR 0008: where each booking's total came from (<c>Static</c>, <c>PricingService</c> or <c>Fallback</c>).
    /// Existing bookings were all priced at the static rate, so the constant default backfills them; on PostgreSQL 11+
    /// adding a column with a constant default does not rewrite the table. The CHECK is validated in the same step (one
    /// scan of a small table). No new grant: booking_app's table-level SELECT, INSERT, UPDATE on "Bookings" covers the
    /// column.
    /// </summary>
    public partial class AddPriceSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PriceSource",
                table: "Bookings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Static");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Bookings_PriceSource",
                table: "Bookings",
                sql: "\"PriceSource\" IN ('Static', 'PricingService', 'Fallback')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Bookings_PriceSource",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "PriceSource",
                table: "Bookings");
        }
    }
}
