using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-72 (B-10): the <c>Hotels</c> catalogue with the Grand Hotel (1) and the Red Sea Resort (2), and the Red Sea
    /// Resort's 8 rooms (ids 13-20). <c>Rooms.HotelId</c> now references <c>Hotels</c>, and <c>Bookings</c> references
    /// its room as <c>(RoomId, HotelId)</c> (through <c>AK_Rooms_Id_HotelId</c>), so a booking's hotel is always its
    /// room's. Existing rows are all hotel 1 (the column default since F-10), so the new keys hold without a data fix.
    /// booking_app gets SELECT only on <c>Hotels</c> (reference data, ADR 0018). <c>Down()</c> raises an error while
    /// any booking is outside hotel 1: it never drops booking history.
    /// </summary>
    public partial class AddHotels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_Rooms_RoomId",
                table: "Bookings");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_RoomId",
                table: "Bookings");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Rooms_Id_HotelId",
                table: "Rooms",
                columns: new[] { "Id", "HotelId" });

            migrationBuilder.CreateTable(
                name: "Hotels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    City = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Hotels", x => x.Id);
                    table.CheckConstraint("CK_Hotels_Id", "\"Id\" > 0");
                    table.CheckConstraint("CK_Hotels_TimeZone", "\"TimeZone\" ~ '^[A-Za-z][A-Za-z0-9_+-]*(/[A-Za-z0-9_+-]+)*$'");
                });

            migrationBuilder.InsertData(
                table: "Hotels",
                columns: new[] { "Id", "City", "Name", "TimeZone" },
                values: new object[,]
                {
                    { 1, "Tel Aviv", "Grand Hotel", "Asia/Jerusalem" },
                    { 2, "Eilat", "Red Sea Resort", "Asia/Jerusalem" }
                });

            migrationBuilder.InsertData(
                table: "Rooms",
                columns: new[] { "Id", "HotelId", "RoomNumber", "RoomType", "Status" },
                values: new object[,]
                {
                    { 13, 2, "101", "Standard", "Active" },
                    { 14, 2, "102", "Standard", "Active" },
                    { 15, 2, "103", "Standard", "Active" },
                    { 16, 2, "201", "Deluxe", "Active" },
                    { 17, 2, "202", "Deluxe", "Active" },
                    { 18, 2, "203", "Deluxe", "Active" },
                    { 19, 2, "301", "Suite", "Active" },
                    { 20, 2, "302", "Suite", "Active" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_RoomId_HotelId",
                table: "Bookings",
                columns: new[] { "RoomId", "HotelId" });

            migrationBuilder.CreateIndex(
                name: "IX_Hotels_Name",
                table: "Hotels",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Bookings_Rooms_RoomId_HotelId",
                table: "Bookings",
                columns: new[] { "RoomId", "HotelId" },
                principalTable: "Rooms",
                principalColumns: new[] { "Id", "HotelId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Rooms_Hotels_HotelId",
                table: "Rooms",
                column: "HotelId",
                principalTable: "Hotels",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""GRANT SELECT ON "Hotels" TO booking_app;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Never drop booking history: a booking in another hotel than the Grand Hotel blocks the rollback.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    -- Held to commit: no booking can enter another hotel between this check and the rollback.
                    LOCK TABLE "Bookings" IN SHARE MODE;
                    IF EXISTS (SELECT 1 FROM "Bookings" WHERE "HotelId" <> 1) THEN
                        RAISE EXCEPTION 'AddHotels cannot be rolled back: bookings exist outside hotel 1.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_Rooms_RoomId_HotelId",
                table: "Bookings");

            migrationBuilder.DropForeignKey(
                name: "FK_Rooms_Hotels_HotelId",
                table: "Rooms");

            migrationBuilder.DropTable(
                name: "Hotels");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Rooms_Id_HotelId",
                table: "Rooms");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_RoomId_HotelId",
                table: "Bookings");

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 13);

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 14);

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 15);

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 16);

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 17);

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 18);

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 19);

            migrationBuilder.DeleteData(
                table: "Rooms",
                keyColumn: "Id",
                keyValue: 20);

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_RoomId",
                table: "Bookings",
                column: "RoomId");

            migrationBuilder.AddForeignKey(
                name: "FK_Bookings_Rooms_RoomId",
                table: "Bookings",
                column: "RoomId",
                principalTable: "Rooms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
