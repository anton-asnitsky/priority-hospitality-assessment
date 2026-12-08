CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    CREATE TABLE "Notifications" (
        "Id" uuid NOT NULL,
        "SourceEventId" uuid NOT NULL,
        "EventType" character varying(64) NOT NULL,
        "BookingId" uuid NOT NULL,
        "GuestId" uuid NOT NULL,
        "Kind" character varying(16) NOT NULL,
        "Outcome" character varying(32) NOT NULL,
        "Languages" character varying(32) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Notifications" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Notifications_Kind" CHECK ("Kind" IN ('Confirmation', 'Change', 'Cancellation')),
        CONSTRAINT "CK_Notifications_Languages" CHECK ("Languages" ~ '^[a-z]{2}(,[a-z]{2})*$'),
        CONSTRAINT "CK_Notifications_Outcome" CHECK ("Outcome" IN ('Sent', 'SkippedGuestNotFound'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    CREATE TABLE "ProcessedMessages" (
        "EventId" uuid NOT NULL,
        "Consumer" character varying(64) NOT NULL,
        "ProcessedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_ProcessedMessages" PRIMARY KEY ("EventId", "Consumer")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    CREATE INDEX "IX_Notifications_BookingId" ON "Notifications" ("BookingId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    CREATE INDEX "IX_Notifications_GuestId" ON "Notifications" ("GuestId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    CREATE UNIQUE INDEX "IX_Notifications_SourceEventId" ON "Notifications" ("SourceEventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    CREATE INDEX "IX_ProcessedMessages_ProcessedAt" ON "ProcessedMessages" ("ProcessedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    GRANT SELECT, INSERT ON "Notifications" TO notification_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    GRANT SELECT, INSERT, DELETE ON "ProcessedMessages" TO notification_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    ALTER TABLE "ProcessedMessages" SET (autovacuum_vacuum_scale_factor = 0.05);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207175632_InitialSchema') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207175632_InitialSchema', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208142129_AllowErasurePurge') THEN
    GRANT DELETE ON "Notifications" TO notification_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208142129_AllowErasurePurge') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208142129_AllowErasurePurge', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195417_AddTierUpgradeNotifications') THEN
    ALTER TABLE "Notifications" DROP CONSTRAINT "CK_Notifications_Kind";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195417_AddTierUpgradeNotifications') THEN
    ALTER TABLE "Notifications" ALTER COLUMN "BookingId" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195417_AddTierUpgradeNotifications') THEN
    ALTER TABLE "Notifications" ADD CONSTRAINT "CK_Notifications_BookingId" CHECK (("Kind" = 'TierUpgrade') = ("BookingId" IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195417_AddTierUpgradeNotifications') THEN
    ALTER TABLE "Notifications" ADD CONSTRAINT "CK_Notifications_Kind" CHECK ("Kind" IN ('Confirmation', 'Change', 'Cancellation', 'TierUpgrade'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208195417_AddTierUpgradeNotifications') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208195417_AddTierUpgradeNotifications', '10.0.15');
    END IF;
END $EF$;
COMMIT;

