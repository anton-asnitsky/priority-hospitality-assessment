using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pricing.Api.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-53: database <c>pricing</c> (services.md 6.2). <c>BookedStays</c> is the occupancy projection of booking events
    /// (no guest id, no amount; stream version for idempotency); <c>RoomInventory</c> mirrors booking-api's rooms.
    /// pricing_app may SELECT, INSERT, UPDATE and DELETE both: stays change with every event and are purged a week after
    /// check-out, and the inventory is replaced on each reload. No personal data is stored.
    /// </summary>
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BookedStays",
                columns: table => new
                {
                    BookingId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelId = table.Column<int>(type: "integer", nullable: false),
                    RoomType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CheckIn = table.Column<DateOnly>(type: "date", nullable: false),
                    CheckOut = table.Column<DateOnly>(type: "date", nullable: false),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    StreamVersion = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookedStays", x => x.BookingId);
                    table.CheckConstraint("CK_BookedStays_Dates", "\"CheckOut\" > \"CheckIn\"");
                    table.CheckConstraint("CK_BookedStays_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                    table.CheckConstraint("CK_BookedStays_StreamVersion", "\"StreamVersion\" >= 1");
                });

            migrationBuilder.CreateTable(
                name: "RoomInventory",
                columns: table => new
                {
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    HotelId = table.Column<int>(type: "integer", nullable: false),
                    RoomType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoomInventory", x => x.RoomId);
                    table.CheckConstraint("CK_RoomInventory_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                    table.CheckConstraint("CK_RoomInventory_Status", "\"Status\" IN ('Active', 'Maintenance', 'OutOfService')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_BookedStays_Active",
                table: "BookedStays",
                columns: new[] { "HotelId", "RoomType", "CheckIn", "CheckOut" },
                filter: "NOT \"Cancelled\"");

            migrationBuilder.CreateIndex(
                name: "IX_BookedStays_CheckOut",
                table: "BookedStays",
                column: "CheckOut");

            migrationBuilder.CreateIndex(
                name: "IX_RoomInventory_HotelId_RoomType",
                table: "RoomInventory",
                columns: new[] { "HotelId", "RoomType" });

            migrationBuilder.Sql("""GRANT SELECT, INSERT, UPDATE, DELETE ON "BookedStays" TO pricing_app;""");
            migrationBuilder.Sql("""GRANT SELECT, INSERT, UPDATE, DELETE ON "RoomInventory" TO pricing_app;""");
        }

        /// <inheritdoc />
        /// <remarks>No REVOKE needed: DROP TABLE removes the grants made in Up.</remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookedStays");

            migrationBuilder.DropTable(
                name: "RoomInventory");
        }
    }
}
