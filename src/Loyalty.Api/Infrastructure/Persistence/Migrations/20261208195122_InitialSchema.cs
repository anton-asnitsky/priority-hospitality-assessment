using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Loyalty.Api.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-71: database <c>loyalty</c> (services.md 6.5). <c>Members</c> and <c>BookingAccruals</c> are the per-guest and
    /// per-booking state; <c>PointsLedger</c> is append-only (unique <c>SourceEventId</c> makes every event count once);
    /// <c>TierRules</c> is seeded reference data; <c>OutboxMessages</c> and <c>public.outbox_claim</c> are the same
    /// transactional outbox as booking's AddOutbox (ADR 0006, ADR 0018 rules 2, 6, 7). loyalty_app may SELECT, INSERT and
    /// UPDATE members and accruals, only SELECT and INSERT the ledger (no UPDATE or DELETE), only SELECT the tier rules,
    /// and SELECT, INSERT, UPDATE and DELETE the outbox (claim, mark published, retention clean-up).
    /// </summary>
    public partial class InitialSchema : Migration
    {
        private const string ClaimSignature = "public.outbox_claim(integer, integer)";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BookingAccruals",
                columns: table => new
                {
                    BookingId = table.Column<Guid>(type: "uuid", nullable: false),
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    HotelId = table.Column<int>(type: "integer", nullable: false),
                    CheckOut = table.Column<DateOnly>(type: "date", nullable: false),
                    Points = table.Column<int>(type: "integer", nullable: false),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    StreamVersion = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookingAccruals", x => x.BookingId);
                    table.CheckConstraint("CK_BookingAccruals_Cancelled", "NOT \"Cancelled\" OR \"Points\" = 0");
                    table.CheckConstraint("CK_BookingAccruals_HotelId", "\"HotelId\" > 0");
                    table.CheckConstraint("CK_BookingAccruals_Points", "\"Points\" >= 0");
                    table.CheckConstraint("CK_BookingAccruals_StreamVersion", "\"StreamVersion\" >= 1");
                });

            migrationBuilder.CreateTable(
                name: "Members",
                columns: table => new
                {
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Tier = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    PointsBalance = table.Column<int>(type: "integer", nullable: false),
                    PendingPoints = table.Column<int>(type: "integer", nullable: false),
                    NextPostingOn = table.Column<DateOnly>(type: "date", nullable: true),
                    StreamVersion = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ErasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Members", x => x.GuestId);
                    table.CheckConstraint("CK_Members_Erased", "\"ErasedAt\" IS NULL OR (\"Tier\" IS NULL AND \"PendingPoints\" = 0 AND \"NextPostingOn\" IS NULL)");
                    table.CheckConstraint("CK_Members_PendingPoints", "\"PendingPoints\" >= 0");
                    table.CheckConstraint("CK_Members_StreamVersion", "\"StreamVersion\" >= 0");
                    table.CheckConstraint("CK_Members_Tier", "\"Tier\" IS NULL OR \"Tier\" IN ('Silver', 'Gold', 'Platinum')");
                });

            migrationBuilder.CreateTable(
                name: "OutboxMessages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RoutingKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    Headers = table.Column<string>(type: "jsonb", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxMessages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PointsLedger",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    GuestId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Points = table.Column<int>(type: "integer", nullable: false),
                    BookingId = table.Column<Guid>(type: "uuid", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    ActorRole = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PointsLedger", x => x.Id);
                    table.CheckConstraint("CK_PointsLedger_Kind", "\"Kind\" IN ('Earn', 'Adjust', 'Reverse', 'Manual')");
                    table.CheckConstraint("CK_PointsLedger_Points", "\"Points\" <> 0");
                    table.CheckConstraint("CK_PointsLedger_Source", "(\"Kind\" = 'Manual' AND \"BookingId\" IS NULL AND \"ReasonCode\" IN ('Goodwill', 'Correction') AND \"ActorRole\" = 'Admin') OR (\"Kind\" <> 'Manual' AND \"BookingId\" IS NOT NULL AND \"ReasonCode\" IS NULL AND \"ActorRole\" IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "TierRules",
                columns: table => new
                {
                    Tier = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Rank = table.Column<int>(type: "integer", nullable: false),
                    MinPoints = table.Column<int>(type: "integer", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    LateCheckout = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TierRules", x => x.Tier);
                    table.CheckConstraint("CK_TierRules_DiscountPercent", "\"DiscountPercent\" >= 0 AND \"DiscountPercent\" <= 50");
                    table.CheckConstraint("CK_TierRules_MinPoints", "\"MinPoints\" > 0");
                    table.CheckConstraint("CK_TierRules_Rank", "\"Rank\" >= 1");
                    table.CheckConstraint("CK_TierRules_Tier", "\"Tier\" IN ('Silver', 'Gold', 'Platinum')");
                });

            migrationBuilder.InsertData(
                table: "TierRules",
                columns: new[] { "Tier", "DiscountPercent", "LateCheckout", "MinPoints", "Rank" },
                values: new object[,]
                {
                    { "Gold", 5m, true, 10000, 2 },
                    { "Platinum", 10m, true, 25000, 3 },
                    { "Silver", 2m, false, 5000, 1 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_BookingAccruals_GuestId",
                table: "BookingAccruals",
                column: "GuestId");

            migrationBuilder.CreateIndex(
                name: "IX_Members_NextPostingOn",
                table: "Members",
                column: "NextPostingOn",
                filter: "\"NextPostingOn\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_EventId",
                table: "OutboxMessages",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Pending",
                table: "OutboxMessages",
                columns: new[] { "NextAttemptAt", "Id" },
                filter: "\"PublishedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_PublishedAt",
                table: "OutboxMessages",
                column: "PublishedAt",
                filter: "\"PublishedAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PointsLedger_GuestId_Id",
                table: "PointsLedger",
                columns: new[] { "GuestId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_PointsLedger_SourceEventId",
                table: "PointsLedger",
                column: "SourceEventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TierRules_MinPoints",
                table: "TierRules",
                column: "MinPoints",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TierRules_Rank",
                table: "TierRules",
                column: "Rank",
                unique: true);

            migrationBuilder.Sql("""
                CREATE FUNCTION public.outbox_claim(p_batch integer, p_lease_seconds integer)
                RETURNS SETOF public."OutboxMessages"
                LANGUAGE sql
                VOLATILE
                SECURITY INVOKER
                AS $fn$
                    WITH claimed AS MATERIALIZED (
                        SELECT c."Id"
                        FROM public."OutboxMessages" AS c
                        WHERE c."PublishedAt" IS NULL
                          AND c."NextAttemptAt" <= now()
                        ORDER BY c."NextAttemptAt", c."Id"
                        LIMIT LEAST(GREATEST(p_batch, 1), 500)
                        FOR UPDATE SKIP LOCKED
                    )
                    UPDATE public."OutboxMessages" AS o
                    SET "NextAttemptAt" = now() + make_interval(secs => LEAST(GREATEST(p_lease_seconds, 1), 3600)),
                        "AttemptCount" = o."AttemptCount" + 1
                    FROM claimed
                    WHERE o."Id" = claimed."Id"
                    RETURNING o.*
                $fn$;
                """);
            migrationBuilder.Sql($"REVOKE ALL ON FUNCTION {ClaimSignature} FROM PUBLIC;");
            migrationBuilder.Sql($"GRANT EXECUTE ON FUNCTION {ClaimSignature} TO loyalty_app;");
            // Every row is updated twice (claim, published) on indexed columns, so no update is HOT:
            // vacuum this small, hot table far earlier than the 20 % default.
            migrationBuilder.Sql("""
                ALTER TABLE "OutboxMessages" SET (
                    autovacuum_vacuum_scale_factor = 0.01,
                    autovacuum_vacuum_threshold = 1000,
                    autovacuum_analyze_scale_factor = 0.02);
                """);
            migrationBuilder.Sql("""
                GRANT SELECT, INSERT, UPDATE, DELETE ON "OutboxMessages" TO loyalty_app;
                GRANT USAGE ON SEQUENCE "OutboxMessages_Id_seq" TO loyalty_app;
                GRANT SELECT, INSERT, UPDATE ON "Members" TO loyalty_app;
                GRANT SELECT, INSERT, UPDATE ON "BookingAccruals" TO loyalty_app;
                GRANT SELECT, INSERT ON "PointsLedger" TO loyalty_app;
                GRANT USAGE ON SEQUENCE "PointsLedger_Id_seq" TO loyalty_app;
                GRANT SELECT ON "TierRules" TO loyalty_app;
                """);
        }

        /// <inheritdoc />
        /// <remarks>No REVOKE needed: DROP FUNCTION and DROP TABLE remove the grants made in Up.</remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"DROP FUNCTION {ClaimSignature};");

            migrationBuilder.DropTable(
                name: "BookingAccruals");

            migrationBuilder.DropTable(
                name: "Members");

            migrationBuilder.DropTable(
                name: "OutboxMessages");

            migrationBuilder.DropTable(
                name: "PointsLedger");

            migrationBuilder.DropTable(
                name: "TierRules");
        }
    }
}
