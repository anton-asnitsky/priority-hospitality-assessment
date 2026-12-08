CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    CREATE TABLE "BookingFacts" (
        "BookingId" uuid NOT NULL,
        "HotelId" integer NOT NULL,
        "RoomType" character varying(16) NOT NULL,
        "CheckIn" date NOT NULL,
        "CheckOut" date NOT NULL,
        "Nights" integer NOT NULL,
        "TotalAmount" numeric(12,2) NOT NULL,
        "Currency" character(3) NOT NULL,
        "Cancelled" boolean NOT NULL,
        "BookedAt" timestamp with time zone,
        "CancelledAt" timestamp with time zone,
        "StreamVersion" integer NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_BookingFacts" PRIMARY KEY ("BookingId"),
        CONSTRAINT "CK_BookingFacts_Currency" CHECK ("Currency" ~ '^[A-Z]{3}$'),
        CONSTRAINT "CK_BookingFacts_Dates" CHECK ("CheckOut" > "CheckIn"),
        CONSTRAINT "CK_BookingFacts_HotelId" CHECK ("HotelId" > 0),
        CONSTRAINT "CK_BookingFacts_Nights" CHECK ("Nights" = "CheckOut" - "CheckIn"),
        CONSTRAINT "CK_BookingFacts_RoomType" CHECK ("RoomType" IN ('Standard', 'Deluxe', 'Suite')),
        CONSTRAINT "CK_BookingFacts_StreamVersion" CHECK ("StreamVersion" >= 1),
        CONSTRAINT "CK_BookingFacts_TotalAmount" CHECK ("TotalAmount" >= 0)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    CREATE TABLE "RoomInventory" (
        "RoomId" integer NOT NULL,
        "HotelId" integer NOT NULL,
        "RoomType" character varying(16) NOT NULL,
        "Status" character varying(16) NOT NULL,
        CONSTRAINT "PK_RoomInventory" PRIMARY KEY ("RoomId"),
        CONSTRAINT "CK_RoomInventory_HotelId" CHECK ("HotelId" > 0),
        CONSTRAINT "CK_RoomInventory_RoomType" CHECK ("RoomType" IN ('Standard', 'Deluxe', 'Suite')),
        CONSTRAINT "CK_RoomInventory_Status" CHECK ("Status" IN ('Active', 'Maintenance', 'OutOfService'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    CREATE INDEX "IX_BookingFacts_ActiveStays" ON "BookingFacts" ("HotelId", "CheckOut", "CheckIn") WHERE NOT "Cancelled";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    CREATE INDEX "IX_BookingFacts_HotelId_BookedAt" ON "BookingFacts" ("HotelId", "BookedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    CREATE INDEX "IX_BookingFacts_HotelId_CancelledAt" ON "BookingFacts" ("HotelId", "CancelledAt") WHERE "CancelledAt" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    CREATE INDEX "IX_RoomInventory_HotelId_RoomType" ON "RoomInventory" ("HotelId", "RoomType");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    GRANT SELECT, INSERT, UPDATE ON "BookingFacts" TO analytics_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    GRANT SELECT, INSERT, UPDATE, DELETE ON "RoomInventory" TO analytics_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208170858_InitialSchema') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208170858_InitialSchema', '10.0.15');
    END IF;
END $EF$;
COMMIT;

