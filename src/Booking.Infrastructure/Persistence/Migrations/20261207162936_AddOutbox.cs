using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// F-52 (ADR 0006): the transactional outbox and <c>public.outbox_claim</c> (ADR 0018 rules 2, 6, 7). The relay
    /// leases a batch in one statement: a MATERIALIZED CTE with <c>FOR UPDATE SKIP LOCKED</c> (evaluated once) lets API replicas claim disjoint rows, and moving
    /// <c>NextAttemptAt</c> forward by the lease hides the rows without holding a transaction open while publishing; a
    /// crashed relay's rows come back when the lease ends. Batch and lease are clamped, so a bad argument cannot scan
    /// or hide the whole table. <c>VOLATILE SECURITY INVOKER</c>, no SET clause: it runs with booking_app's own grants.
    /// The relay fences its later updates on <c>AttemptCount</c>, the lease token. Aggressive autovacuum: no update is HOT.
    /// The body is a constant (rule 7): a later change is a new migration with CREATE OR REPLACE.
    /// booking_app gets SELECT, INSERT, UPDATE (claim, mark published) and DELETE (retention clean-up of published rows).
    /// </summary>
    public partial class AddOutbox : Migration
    {
        private const string ClaimSignature = "public.outbox_claim(integer, integer)";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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
            migrationBuilder.Sql($"GRANT EXECUTE ON FUNCTION {ClaimSignature} TO booking_app;");
            migrationBuilder.Sql("""
                GRANT SELECT, INSERT, UPDATE, DELETE ON "OutboxMessages" TO booking_app;
                GRANT USAGE ON SEQUENCE "OutboxMessages_Id_seq" TO booking_app;
                """);
            // Every row is updated twice (claim, published) on indexed columns, so no update is HOT:
            // vacuum this small, hot table far earlier than the 20 % default.
            migrationBuilder.Sql("""
                ALTER TABLE "OutboxMessages" SET (
                    autovacuum_vacuum_scale_factor = 0.01,
                    autovacuum_vacuum_threshold = 1000,
                    autovacuum_analyze_scale_factor = 0.02);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"DROP FUNCTION {ClaimSignature};");

            migrationBuilder.DropTable(
                name: "OutboxMessages");
        }
    }
}
