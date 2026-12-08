CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE TABLE "BookingAccruals" (
        "BookingId" uuid NOT NULL,
        "GuestId" uuid NOT NULL,
        "HotelId" integer NOT NULL,
        "CheckOut" date NOT NULL,
        "Points" integer NOT NULL,
        "Cancelled" boolean NOT NULL,
        "StreamVersion" integer NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_BookingAccruals" PRIMARY KEY ("BookingId"),
        CONSTRAINT "CK_BookingAccruals_Cancelled" CHECK (NOT "Cancelled" OR "Points" = 0),
        CONSTRAINT "CK_BookingAccruals_HotelId" CHECK ("HotelId" > 0),
        CONSTRAINT "CK_BookingAccruals_Points" CHECK ("Points" >= 0),
        CONSTRAINT "CK_BookingAccruals_StreamVersion" CHECK ("StreamVersion" >= 1)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE TABLE "Members" (
        "GuestId" uuid NOT NULL,
        "Tier" character varying(16),
        "PointsBalance" integer NOT NULL,
        "PendingPoints" integer NOT NULL,
        "NextPostingOn" date,
        "StreamVersion" integer NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        "ErasedAt" timestamp with time zone,
        CONSTRAINT "PK_Members" PRIMARY KEY ("GuestId"),
        CONSTRAINT "CK_Members_Erased" CHECK ("ErasedAt" IS NULL OR ("Tier" IS NULL AND "PendingPoints" = 0 AND "NextPostingOn" IS NULL)),
        CONSTRAINT "CK_Members_PendingPoints" CHECK ("PendingPoints" >= 0),
        CONSTRAINT "CK_Members_StreamVersion" CHECK ("StreamVersion" >= 0),
        CONSTRAINT "CK_Members_Tier" CHECK ("Tier" IS NULL OR "Tier" IN ('Silver', 'Gold', 'Platinum'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE TABLE "OutboxMessages" (
        "Id" bigint GENERATED ALWAYS AS IDENTITY,
        "EventId" uuid NOT NULL,
        "EventType" character varying(64) NOT NULL,
        "RoutingKey" character varying(128) NOT NULL,
        "Payload" jsonb NOT NULL,
        "Headers" jsonb NOT NULL,
        "OccurredAt" timestamp with time zone NOT NULL,
        "AttemptCount" integer NOT NULL,
        "NextAttemptAt" timestamp with time zone NOT NULL,
        "PublishedAt" timestamp with time zone,
        "LastError" character varying(512),
        CONSTRAINT "PK_OutboxMessages" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE TABLE "PointsLedger" (
        "Id" bigint GENERATED ALWAYS AS IDENTITY,
        "GuestId" uuid NOT NULL,
        "SourceEventId" uuid NOT NULL,
        "Kind" character varying(16) NOT NULL,
        "Points" integer NOT NULL,
        "BookingId" uuid,
        "OccurredAt" timestamp with time zone NOT NULL,
        "RecordedAt" timestamp with time zone NOT NULL,
        "ReasonCode" character varying(16),
        "ActorRole" character varying(16),
        CONSTRAINT "PK_PointsLedger" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_PointsLedger_Kind" CHECK ("Kind" IN ('Earn', 'Adjust', 'Reverse', 'Manual')),
        CONSTRAINT "CK_PointsLedger_Points" CHECK ("Points" <> 0),
        CONSTRAINT "CK_PointsLedger_Source" CHECK (("Kind" = 'Manual' AND "BookingId" IS NULL AND "ReasonCode" IN ('Goodwill', 'Correction') AND "ActorRole" = 'Admin') OR ("Kind" <> 'Manual' AND "BookingId" IS NOT NULL AND "ReasonCode" IS NULL AND "ActorRole" IS NULL))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE TABLE "TierRules" (
        "Tier" character varying(16) NOT NULL,
        "Rank" integer NOT NULL,
        "MinPoints" integer NOT NULL,
        "DiscountPercent" numeric(5,2) NOT NULL,
        "LateCheckout" boolean NOT NULL,
        CONSTRAINT "PK_TierRules" PRIMARY KEY ("Tier"),
        CONSTRAINT "CK_TierRules_DiscountPercent" CHECK ("DiscountPercent" >= 0 AND "DiscountPercent" <= 50),
        CONSTRAINT "CK_TierRules_MinPoints" CHECK ("MinPoints" > 0),
        CONSTRAINT "CK_TierRules_Rank" CHECK ("Rank" >= 1),
        CONSTRAINT "CK_TierRules_Tier" CHECK ("Tier" IN ('Silver', 'Gold', 'Platinum'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    INSERT INTO "TierRules" ("Tier", "DiscountPercent", "LateCheckout", "MinPoints", "Rank")
    VALUES ('Gold', 5.0, TRUE, 10000, 2);
    INSERT INTO "TierRules" ("Tier", "DiscountPercent", "LateCheckout", "MinPoints", "Rank")
    VALUES ('Platinum', 10.0, TRUE, 25000, 3);
    INSERT INTO "TierRules" ("Tier", "DiscountPercent", "LateCheckout", "MinPoints", "Rank")
    VALUES ('Silver', 2.0, FALSE, 5000, 1);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE INDEX "IX_BookingAccruals_GuestId" ON "BookingAccruals" ("GuestId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE INDEX "IX_Members_NextPostingOn" ON "Members" ("NextPostingOn") WHERE "NextPostingOn" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE UNIQUE INDEX "IX_OutboxMessages_EventId" ON "OutboxMessages" ("EventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE INDEX "IX_OutboxMessages_Pending" ON "OutboxMessages" ("NextAttemptAt", "Id") WHERE "PublishedAt" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE INDEX "IX_OutboxMessages_PublishedAt" ON "OutboxMessages" ("PublishedAt") WHERE "PublishedAt" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE INDEX "IX_PointsLedger_GuestId_Id" ON "PointsLedger" ("GuestId", "Id");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE UNIQUE INDEX "IX_PointsLedger_SourceEventId" ON "PointsLedger" ("SourceEventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE UNIQUE INDEX "IX_TierRules_MinPoints" ON "TierRules" ("MinPoints");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    CREATE UNIQUE INDEX "IX_TierRules_Rank" ON "TierRules" ("Rank");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    REVOKE ALL ON FUNCTION public.outbox_claim(integer, integer) FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    GRANT EXECUTE ON FUNCTION public.outbox_claim(integer, integer) TO loyalty_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    ALTER TABLE "OutboxMessages" SET (
        autovacuum_vacuum_scale_factor = 0.01,
        autovacuum_vacuum_threshold = 1000,
        autovacuum_analyze_scale_factor = 0.02);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    GRANT SELECT, INSERT, UPDATE, DELETE ON "OutboxMessages" TO loyalty_app;
    GRANT USAGE ON SEQUENCE "OutboxMessages_Id_seq" TO loyalty_app;
    GRANT SELECT, INSERT, UPDATE ON "Members" TO loyalty_app;
    GRANT SELECT, INSERT, UPDATE ON "BookingAccruals" TO loyalty_app;
    GRANT SELECT, INSERT ON "PointsLedger" TO loyalty_app;
    GRANT USAGE ON SEQUENCE "PointsLedger_Id_seq" TO loyalty_app;
    GRANT SELECT ON "TierRules" TO loyalty_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195122_InitialSchema') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208195122_InitialSchema', '10.0.15');
    END IF;
END $EF$;
COMMIT;

