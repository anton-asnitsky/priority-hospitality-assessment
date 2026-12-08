CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    CREATE TABLE "BookedStays" (
        "BookingId" uuid NOT NULL,
        "HotelId" integer NOT NULL,
        "RoomType" character varying(16) NOT NULL,
        "CheckIn" date NOT NULL,
        "CheckOut" date NOT NULL,
        "Cancelled" boolean NOT NULL,
        "StreamVersion" integer NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_BookedStays" PRIMARY KEY ("BookingId"),
        CONSTRAINT "CK_BookedStays_Dates" CHECK ("CheckOut" > "CheckIn"),
        CONSTRAINT "CK_BookedStays_RoomType" CHECK ("RoomType" IN ('Standard', 'Deluxe', 'Suite')),
        CONSTRAINT "CK_BookedStays_StreamVersion" CHECK ("StreamVersion" >= 1)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    CREATE TABLE "RoomInventory" (
        "RoomId" integer NOT NULL,
        "HotelId" integer NOT NULL,
        "RoomType" character varying(16) NOT NULL,
        "Status" character varying(16) NOT NULL,
        CONSTRAINT "PK_RoomInventory" PRIMARY KEY ("RoomId"),
        CONSTRAINT "CK_RoomInventory_RoomType" CHECK ("RoomType" IN ('Standard', 'Deluxe', 'Suite')),
        CONSTRAINT "CK_RoomInventory_Status" CHECK ("Status" IN ('Active', 'Maintenance', 'OutOfService'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    CREATE INDEX "IX_BookedStays_Active" ON "BookedStays" ("HotelId", "RoomType", "CheckIn", "CheckOut") WHERE NOT "Cancelled";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    CREATE INDEX "IX_BookedStays_CheckOut" ON "BookedStays" ("CheckOut");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    CREATE INDEX "IX_RoomInventory_HotelId_RoomType" ON "RoomInventory" ("HotelId", "RoomType");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    GRANT SELECT, INSERT, UPDATE, DELETE ON "BookedStays" TO pricing_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    GRANT SELECT, INSERT, UPDATE, DELETE ON "RoomInventory" TO pricing_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207184358_InitialSchema') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207184358_InitialSchema', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208210528_AddMemberTiers') THEN
    CREATE TABLE "MemberTiers" (
        "GuestId" uuid NOT NULL,
        "Tier" character varying(16),
        "StreamVersion" integer NOT NULL,
        "Erased" boolean NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_MemberTiers" PRIMARY KEY ("GuestId"),
        CONSTRAINT "CK_MemberTiers_Erased" CHECK (NOT "Erased" OR "Tier" IS NULL),
        CONSTRAINT "CK_MemberTiers_StreamVersion" CHECK ("StreamVersion" >= 1 OR ("Erased" AND "StreamVersion" = 0)),
        CONSTRAINT "CK_MemberTiers_Tier" CHECK ("Tier" IS NULL OR "Tier" IN ('Silver', 'Gold', 'Platinum'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208210528_AddMemberTiers') THEN
    GRANT SELECT, INSERT, UPDATE ON "MemberTiers" TO pricing_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208210528_AddMemberTiers') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208210528_AddMemberTiers', '10.0.15');
    END IF;
END $EF$;
COMMIT;

