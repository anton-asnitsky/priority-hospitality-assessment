using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Analytics.Api.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-68: database <c>analytics</c> (services.md 6.4). <c>BookingFacts</c> is the projection of booking events (no guest
    /// id; stream version for idempotency); <c>RoomInventory</c> mirrors booking-api's rooms. analytics_app may SELECT,
    /// INSERT and UPDATE facts (an event never deletes one) and SELECT, INSERT, UPDATE and DELETE the inventory, which is
    /// replaced on each reload. No personal data is stored.
    /// </summary>
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BookingFacts",
                columns: table => new
                {
                    BookingId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelId = table.Column<int>(type: "integer", nullable: false),
                    RoomType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CheckIn = table.Column<DateOnly>(type: "date", nullable: false),
                    CheckOut = table.Column<DateOnly>(type: "date", nullable: false),
                    Nights = table.Column<int>(type: "integer", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    BookedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StreamVersion = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookingFacts", x => x.BookingId);
                    table.CheckConstraint("CK_BookingFacts_Currency", "\"Currency\" ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("CK_BookingFacts_Dates", "\"CheckOut\" > \"CheckIn\"");
                    table.CheckConstraint("CK_BookingFacts_HotelId", "\"HotelId\" > 0");
                    table.CheckConstraint("CK_BookingFacts_Nights", "\"Nights\" = \"CheckOut\" - \"CheckIn\"");
                    table.CheckConstraint("CK_BookingFacts_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                    table.CheckConstraint("CK_BookingFacts_StreamVersion", "\"StreamVersion\" >= 1");
                    table.CheckConstraint("CK_BookingFacts_TotalAmount", "\"TotalAmount\" >= 0");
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
                    table.CheckConstraint("CK_RoomInventory_HotelId", "\"HotelId\" > 0");
                    table.CheckConstraint("CK_RoomInventory_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                    table.CheckConstraint("CK_RoomInventory_Status", "\"Status\" IN ('Active', 'Maintenance', 'OutOfService')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_BookingFacts_ActiveStays",
                table: "BookingFacts",
                columns: new[] { "HotelId", "CheckOut", "CheckIn" },
                filter: "NOT \"Cancelled\"");

            migrationBuilder.CreateIndex(
                name: "IX_BookingFacts_HotelId_BookedAt",
                table: "BookingFacts",
                columns: new[] { "HotelId", "BookedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BookingFacts_HotelId_CancelledAt",
                table: "BookingFacts",
                columns: new[] { "HotelId", "CancelledAt" },
                filter: "\"CancelledAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_RoomInventory_HotelId_RoomType",
                table: "RoomInventory",
                columns: new[] { "HotelId", "RoomType" });

            migrationBuilder.Sql("""GRANT SELECT, INSERT, UPDATE ON "BookingFacts" TO analytics_app;""");
            migrationBuilder.Sql("""GRANT SELECT, INSERT, UPDATE, DELETE ON "RoomInventory" TO analytics_app;""");
        }

        /// <inheritdoc />
        /// <remarks>No REVOKE needed: DROP TABLE removes the grants made in Up.</remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookingFacts");

            migrationBuilder.DropTable(
                name: "RoomInventory");
        }
    }
}
