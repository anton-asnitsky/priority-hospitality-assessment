using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-70 (B-08): <c>GuestPreferences</c>, 1:1 with <c>Guests</c>. Every value is a code the database checks (RR-14
    /// condition: no free text); dietary restrictions and a consent time exist together or not at all. booking_app gets
    /// SELECT, INSERT, UPDATE, DELETE (ADR 0018): a guest replaces or clears their preferences, and erasure deletes them
    /// (ADR 0015 step 2). <c>Down()</c> drops the table with its data and grants: preferences are not kept after a
    /// rollback (special-category data, export them first if needed). A new code needs a migration replacing the CHECK.
    /// </summary>
    public partial class AddGuestPreferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GuestPreferences",
                columns: table => new
                {
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoomType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Floor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    BedType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    DietaryRestrictions = table.Column<string[]>(type: "text[]", nullable: false),
                    DietaryConsentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuestPreferences", x => x.GuestId);
                    table.CheckConstraint("CK_GuestPreferences_BedType", "\"BedType\" IS NULL OR \"BedType\" IN ('King', 'Queen', 'Twin')");
                    table.CheckConstraint("CK_GuestPreferences_Dietary_Codes", "\"DietaryRestrictions\" <@ ARRAY['Vegetarian', 'Vegan', 'GlutenFree', 'LactoseFree', 'NutAllergy', 'ShellfishAllergy', 'Halal', 'Kosher']::text[] AND array_position(\"DietaryRestrictions\", NULL) IS NULL");
                    table.CheckConstraint("CK_GuestPreferences_Dietary_Consent", "(cardinality(\"DietaryRestrictions\") = 0) = (\"DietaryConsentAt\" IS NULL)");
                    table.CheckConstraint("CK_GuestPreferences_Floor", "\"Floor\" IS NULL OR \"Floor\" IN ('Low', 'Middle', 'High')");
                    table.CheckConstraint("CK_GuestPreferences_RoomType", "\"RoomType\" IS NULL OR \"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                    table.ForeignKey(
                        name: "FK_GuestPreferences_Guests_GuestId",
                        column: x => x.GuestId,
                        principalTable: "Guests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""GRANT SELECT, INSERT, UPDATE, DELETE ON "GuestPreferences" TO booking_app;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuestPreferences");
        }
    }
}
