using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditLog",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    Action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EntityType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Timestamp = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Changes = table.Column<string>(type: "jsonb", nullable: true),
                    CorrelationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Guests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LastName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Guests", x => x.Id);
                    table.CheckConstraint("CK_Guests_Email_Lowercase", "\"Email\" = lower(\"Email\")");
                });

            migrationBuilder.CreateTable(
                name: "Rooms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    RoomNumber = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    RoomType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    HotelId = table.Column<int>(type: "integer", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Rooms", x => x.Id);
                    table.CheckConstraint("CK_Rooms_RoomType", "\"RoomType\" IN ('Standard', 'Deluxe', 'Suite')");
                    table.CheckConstraint("CK_Rooms_Status", "\"Status\" IN ('Active', 'Maintenance', 'OutOfService')");
                });

            migrationBuilder.CreateTable(
                name: "Bookings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoomId = table.Column<int>(type: "integer", nullable: false),
                    CheckIn = table.Column<DateOnly>(type: "date", nullable: false),
                    CheckOut = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TotalAmount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    HotelId = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bookings", x => x.Id);
                    table.CheckConstraint("CK_Bookings_Dates", "\"CheckOut\" > \"CheckIn\"");
                    table.CheckConstraint("CK_Bookings_Status", "\"Status\" IN ('Confirmed', 'Cancelled', 'CheckedIn', 'CheckedOut')");
                    table.CheckConstraint("CK_Bookings_TotalAmount", "\"TotalAmount\" >= 0");
                    table.ForeignKey(
                        name: "FK_Bookings_Guests_GuestId",
                        column: x => x.GuestId,
                        principalTable: "Guests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Bookings_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Guests",
                columns: new[] { "Id", "Email", "FirstName", "LastName", "Phone" },
                values: new object[,]
                {
                    { new Guid("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3"), "guest1@grandhotel.example", "Avery", "Demo", "+1-202-555-0101" },
                    { new Guid("0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f"), "guest2@grandhotel.example", "Jordan", "Demo", "+1-202-555-0102" }
                });

            migrationBuilder.InsertData(
                table: "Rooms",
                columns: new[] { "Id", "HotelId", "RoomNumber", "RoomType", "Status" },
                values: new object[,]
                {
                    { 1, 1, "101", "Standard", "Active" },
                    { 2, 1, "102", "Standard", "Active" },
                    { 3, 1, "103", "Standard", "Active" },
                    { 4, 1, "104", "Standard", "Active" },
                    { 5, 1, "201", "Deluxe", "Active" },
                    { 6, 1, "202", "Deluxe", "Active" },
                    { 7, 1, "203", "Deluxe", "Active" },
                    { 8, 1, "204", "Deluxe", "Active" },
                    { 9, 1, "301", "Suite", "Active" },
                    { 10, 1, "302", "Suite", "Active" },
                    { 11, 1, "303", "Suite", "Active" },
                    { 12, 1, "304", "Suite", "Active" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_EntityType_EntityId_Timestamp",
                table: "AuditLog",
                columns: new[] { "EntityType", "EntityId", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_GuestId_CheckIn",
                table: "Bookings",
                columns: new[] { "GuestId", "CheckIn" });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_RoomId",
                table: "Bookings",
                column: "RoomId");

            migrationBuilder.CreateIndex(
                name: "IX_Guests_Email",
                table: "Guests",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Rooms_HotelId_RoomNumber",
                table: "Rooms",
                columns: new[] { "HotelId", "RoomNumber" },
                unique: true);

            // --- Hand-written DDL (DBA team, ADR 0005 / 0018). Full text embedded, never read from a file. ---

            // btree_gist (trusted extension) in its own schema, so privileges on public never touch its functions.
            migrationBuilder.Sql("""
                CREATE SCHEMA extensions;
                CREATE EXTENSION btree_gist WITH SCHEMA extensions;
                """);

            // ADR 0005: no two non-cancelled bookings of a room share a night; the stay is [CheckIn, CheckOut).
            // A violation raises SQLSTATE 23P01, mapped to 409 room_unavailable.
            migrationBuilder.Sql("""
                ALTER TABLE "Bookings" ADD CONSTRAINT "EX_Bookings_Room_NoOverlap"
                  EXCLUDE USING gist ("RoomId" WITH =, daterange("CheckIn", "CheckOut", '[)') WITH &&)
                  WHERE ("Status" <> 'Cancelled');
                """);

            // T-32: the audit log is append-only, even for roles that could be granted more later.
            migrationBuilder.Sql("""
                CREATE FUNCTION public.audit_log_reject_change() RETURNS trigger
                  LANGUAGE plpgsql
                  SECURITY INVOKER
                  SET search_path = pg_catalog, pg_temp
                AS $fn$
                BEGIN
                  RAISE EXCEPTION 'AuditLog is append-only (% rejected)', TG_OP
                    USING ERRCODE = 'insufficient_privilege';
                END;
                $fn$;
                REVOKE ALL ON FUNCTION public.audit_log_reject_change() FROM PUBLIC;

                CREATE TRIGGER "TR_AuditLog_AppendOnly"
                  BEFORE UPDATE OR DELETE ON "AuditLog"
                  FOR EACH ROW EXECUTE FUNCTION public.audit_log_reject_change();
                CREATE TRIGGER "TR_AuditLog_NoTruncate"
                  BEFORE TRUNCATE ON "AuditLog"
                  FOR EACH STATEMENT EXECUTE FUNCTION public.audit_log_reject_change();
                """);

            // ADR 0018 grant matrix for the runtime role (asserted by GrantMatrixTests).
            // booking_app is created by db/init/01-create-databases.sh.
            migrationBuilder.Sql("""
                GRANT USAGE ON SCHEMA extensions TO booking_app;
                GRANT SELECT ON "Rooms" TO booking_app;
                GRANT SELECT, INSERT, UPDATE ON "Guests" TO booking_app;
                GRANT SELECT, INSERT, UPDATE ON "Bookings" TO booking_app;
                GRANT SELECT, INSERT ON "AuditLog" TO booking_app;
                GRANT USAGE ON SEQUENCE "AuditLog_Id_seq" TO booking_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Grants and constraints go with their tables; the trigger function, the extension and its schema do not.
            migrationBuilder.Sql("""
                DROP TRIGGER "TR_AuditLog_NoTruncate" ON "AuditLog";
                DROP TRIGGER "TR_AuditLog_AppendOnly" ON "AuditLog";
                DROP FUNCTION public.audit_log_reject_change();
                """);

            migrationBuilder.DropTable(
                name: "AuditLog");

            migrationBuilder.DropTable(
                name: "Bookings");

            migrationBuilder.DropTable(
                name: "Guests");

            migrationBuilder.DropTable(
                name: "Rooms");

            migrationBuilder.Sql("""
                DROP EXTENSION btree_gist;
                DROP SCHEMA extensions;
                """);
        }
    }
}
