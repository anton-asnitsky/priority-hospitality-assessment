CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE TABLE "AuditLog" (
        "Id" bigint GENERATED ALWAYS AS IDENTITY,
        "Action" character varying(32) NOT NULL,
        "EntityType" character varying(64) NOT NULL,
        "EntityId" character varying(64) NOT NULL,
        "UserId" character varying(64),
        "Timestamp" timestamp with time zone NOT NULL,
        "Changes" jsonb,
        "CorrelationId" character varying(64),
        CONSTRAINT "PK_AuditLog" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE TABLE "Guests" (
        "Id" uuid NOT NULL,
        "FirstName" character varying(100) NOT NULL,
        "LastName" character varying(100) NOT NULL,
        "Email" character varying(254) NOT NULL,
        "Phone" character varying(32) NOT NULL,
        CONSTRAINT "PK_Guests" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Guests_Email_Lowercase" CHECK ("Email" = lower("Email"))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE TABLE "Rooms" (
        "Id" integer NOT NULL,
        "RoomNumber" character varying(10) NOT NULL,
        "RoomType" character varying(20) NOT NULL,
        "Status" character varying(20) NOT NULL,
        "HotelId" integer NOT NULL DEFAULT 1,
        CONSTRAINT "PK_Rooms" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Rooms_RoomType" CHECK ("RoomType" IN ('Standard', 'Deluxe', 'Suite')),
        CONSTRAINT "CK_Rooms_Status" CHECK ("Status" IN ('Active', 'Maintenance', 'OutOfService'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE TABLE "Bookings" (
        "Id" uuid NOT NULL,
        "GuestId" uuid NOT NULL,
        "RoomId" integer NOT NULL,
        "CheckIn" date NOT NULL,
        "CheckOut" date NOT NULL,
        "Status" character varying(20) NOT NULL,
        "TotalAmount" numeric(10,2) NOT NULL,
        "HotelId" integer NOT NULL DEFAULT 1,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Bookings" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Bookings_Dates" CHECK ("CheckOut" > "CheckIn"),
        CONSTRAINT "CK_Bookings_Status" CHECK ("Status" IN ('Confirmed', 'Cancelled', 'CheckedIn', 'CheckedOut')),
        CONSTRAINT "CK_Bookings_TotalAmount" CHECK ("TotalAmount" >= 0),
        CONSTRAINT "FK_Bookings_Guests_GuestId" FOREIGN KEY ("GuestId") REFERENCES "Guests" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_Bookings_Rooms_RoomId" FOREIGN KEY ("RoomId") REFERENCES "Rooms" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    INSERT INTO "Guests" ("Id", "Email", "FirstName", "LastName", "Phone")
    VALUES ('0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3', 'guest1@grandhotel.example', 'Avery', 'Demo', '+1-202-555-0101');
    INSERT INTO "Guests" ("Id", "Email", "FirstName", "LastName", "Phone")
    VALUES ('0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f', 'guest2@grandhotel.example', 'Jordan', 'Demo', '+1-202-555-0102');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (1, 1, '101', 'Standard', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (2, 1, '102', 'Standard', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (3, 1, '103', 'Standard', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (4, 1, '104', 'Standard', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (5, 1, '201', 'Deluxe', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (6, 1, '202', 'Deluxe', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (7, 1, '203', 'Deluxe', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (8, 1, '204', 'Deluxe', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (9, 1, '301', 'Suite', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (10, 1, '302', 'Suite', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (11, 1, '303', 'Suite', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (12, 1, '304', 'Suite', 'Active');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE INDEX "IX_AuditLog_EntityType_EntityId_Timestamp" ON "AuditLog" ("EntityType", "EntityId", "Timestamp");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE INDEX "IX_Bookings_GuestId_CheckIn" ON "Bookings" ("GuestId", "CheckIn");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE INDEX "IX_Bookings_RoomId" ON "Bookings" ("RoomId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE UNIQUE INDEX "IX_Guests_Email" ON "Guests" ("Email");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE UNIQUE INDEX "IX_Rooms_HotelId_RoomNumber" ON "Rooms" ("HotelId", "RoomNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    CREATE SCHEMA extensions;
    CREATE EXTENSION btree_gist WITH SCHEMA extensions;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    ALTER TABLE "Bookings" ADD CONSTRAINT "EX_Bookings_Room_NoOverlap"
      EXCLUDE USING gist ("RoomId" WITH =, daterange("CheckIn", "CheckOut", '[)') WITH &&)
      WHERE ("Status" <> 'Cancelled');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    GRANT USAGE ON SCHEMA extensions TO booking_app;
    GRANT SELECT ON "Rooms" TO booking_app;
    GRANT SELECT, INSERT, UPDATE ON "Guests" TO booking_app;
    GRANT SELECT, INSERT, UPDATE ON "Bookings" TO booking_app;
    GRANT SELECT, INSERT ON "AuditLog" TO booking_app;
    GRANT USAGE ON SEQUENCE "AuditLog_Id_seq" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207063619_InitialSchema') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207063619_InitialSchema', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207073559_AddAvailableRoomsFunction') THEN
    CREATE FUNCTION public.available_rooms(p_hotel_id integer, p_check_in date, p_check_out date)
    RETURNS SETOF public."Rooms"
    LANGUAGE sql
    STABLE
    SECURITY INVOKER
    AS $fn$
        SELECT r.*
        FROM public."Rooms" AS r
        WHERE p_check_in < p_check_out
          AND r."HotelId" = p_hotel_id
          AND r."Status" = 'Active'
          AND NOT EXISTS (
              SELECT 1
              FROM public."Bookings" AS b
              WHERE b."RoomId" = r."Id"
                AND b."Status" <> 'Cancelled'
                AND daterange(b."CheckIn", b."CheckOut", '[)') && daterange(p_check_in, p_check_out, '[)')
          )
    $fn$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207073559_AddAvailableRoomsFunction') THEN
    REVOKE ALL ON FUNCTION public.available_rooms(integer, date, date) FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207073559_AddAvailableRoomsFunction') THEN
    GRANT EXECUTE ON FUNCTION public.available_rooms(integer, date, date) TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207073559_AddAvailableRoomsFunction') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207073559_AddAvailableRoomsFunction', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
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
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    CREATE UNIQUE INDEX "IX_OutboxMessages_EventId" ON "OutboxMessages" ("EventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    CREATE INDEX "IX_OutboxMessages_Pending" ON "OutboxMessages" ("NextAttemptAt", "Id") WHERE "PublishedAt" IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    CREATE INDEX "IX_OutboxMessages_PublishedAt" ON "OutboxMessages" ("PublishedAt") WHERE "PublishedAt" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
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
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    REVOKE ALL ON FUNCTION public.outbox_claim(integer, integer) FROM PUBLIC;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    GRANT EXECUTE ON FUNCTION public.outbox_claim(integer, integer) TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    GRANT SELECT, INSERT, UPDATE, DELETE ON "OutboxMessages" TO booking_app;
    GRANT USAGE ON SEQUENCE "OutboxMessages_Id_seq" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    ALTER TABLE "OutboxMessages" SET (
        autovacuum_vacuum_scale_factor = 0.01,
        autovacuum_vacuum_threshold = 1000,
        autovacuum_analyze_scale_factor = 0.02);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207162936_AddOutbox') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207162936_AddOutbox', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207171647_AddIdempotencyKeys') THEN
    CREATE TABLE "IdempotencyKeys" (
        "UserId" uuid NOT NULL,
        "Key" uuid NOT NULL,
        "RequestHash" character(64) NOT NULL,
        "ResponseStatus" integer NOT NULL,
        "ResponseBody" jsonb NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_IdempotencyKeys" PRIMARY KEY ("UserId", "Key"),
        CONSTRAINT "CK_IdempotencyKeys_Lifetime" CHECK ("ExpiresAt" > "CreatedAt"),
        CONSTRAINT "CK_IdempotencyKeys_RequestHash" CHECK ("RequestHash" ~ '^[0-9a-f]{64}$'),
        CONSTRAINT "CK_IdempotencyKeys_ResponseStatus" CHECK ("ResponseStatus" BETWEEN 200 AND 299)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207171647_AddIdempotencyKeys') THEN
    CREATE INDEX "IX_IdempotencyKeys_ExpiresAt" ON "IdempotencyKeys" ("ExpiresAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207171647_AddIdempotencyKeys') THEN
    GRANT SELECT, INSERT, DELETE ON "IdempotencyKeys" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207171647_AddIdempotencyKeys') THEN
    ALTER TABLE "IdempotencyKeys" SET (autovacuum_vacuum_scale_factor = 0.05);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207171647_AddIdempotencyKeys') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207171647_AddIdempotencyKeys', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211255_AddPriceSource') THEN
    ALTER TABLE "Bookings" ADD "PriceSource" character varying(16) NOT NULL DEFAULT 'Static';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211255_AddPriceSource') THEN
    ALTER TABLE "Bookings" ADD CONSTRAINT "CK_Bookings_PriceSource" CHECK ("PriceSource" IN ('Static', 'PricingService', 'Fallback'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207211255_AddPriceSource') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207211255_AddPriceSource', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    ALTER TABLE "AuditLog" ADD "EventId" uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    CREATE TABLE "BookingEvents" (
        "GlobalPosition" bigint GENERATED ALWAYS AS IDENTITY,
        "StreamId" character varying(64) NOT NULL,
        "StreamVersion" integer NOT NULL,
        "EventId" uuid NOT NULL,
        "EventType" character varying(64) NOT NULL,
        "EventVersion" integer NOT NULL,
        "Data" jsonb NOT NULL,
        "Metadata" jsonb NOT NULL,
        "OccurredAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_BookingEvents" PRIMARY KEY ("GlobalPosition"),
        CONSTRAINT "CK_BookingEvents_EventVersion" CHECK ("EventVersion" >= 1),
        CONSTRAINT "CK_BookingEvents_StreamVersion" CHECK ("StreamVersion" >= 1)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    CREATE UNIQUE INDEX "IX_AuditLog_EventId" ON "AuditLog" ("EventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    CREATE UNIQUE INDEX "IX_BookingEvents_EventId" ON "BookingEvents" ("EventId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    CREATE UNIQUE INDEX "IX_BookingEvents_StreamId_StreamVersion" ON "BookingEvents" ("StreamId", "StreamVersion");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    CREATE FUNCTION public.booking_events_reject_change() RETURNS trigger
      LANGUAGE plpgsql
      SECURITY INVOKER
      SET search_path = pg_catalog, pg_temp
    AS $fn$
    BEGIN
      RAISE EXCEPTION 'BookingEvents is append-only (% rejected)', TG_OP
        USING ERRCODE = 'insufficient_privilege';
    END;
    $fn$;
    REVOKE ALL ON FUNCTION public.booking_events_reject_change() FROM PUBLIC;

    CREATE TRIGGER "TR_BookingEvents_AppendOnly"
      BEFORE UPDATE OR DELETE ON "BookingEvents"
      FOR EACH ROW EXECUTE FUNCTION public.booking_events_reject_change();
    CREATE TRIGGER "TR_BookingEvents_NoTruncate"
      BEFORE TRUNCATE ON "BookingEvents"
      FOR EACH STATEMENT EXECUTE FUNCTION public.booking_events_reject_change();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    INSERT INTO "BookingEvents" ("StreamId", "StreamVersion", "EventId", "EventType", "EventVersion", "Data", "Metadata", "OccurredAt")
    SELECT 'booking-' || b."Id",
           GREATEST((SELECT count(*) FROM "AuditLog" a WHERE a."EntityType" = 'Booking' AND a."EntityId" = b."Id"::text), 1),
           gen_random_uuid(),
           'BookingImported',
           1,
           jsonb_build_object(
             'bookingId', b."Id", 'guestId', b."GuestId", 'roomId', b."RoomId", 'hotelId', b."HotelId",
             'checkIn', b."CheckIn", 'checkOut', b."CheckOut", 'status', b."Status", 'totalAmount', b."TotalAmount",
             'priceSource', b."PriceSource", 'createdAt', b."CreatedAt", 'updatedAt', b."UpdatedAt"),
           jsonb_build_object('importedBy', 'AddEventStore', 'importedAt', now()),
           b."UpdatedAt"
    FROM "Bookings" b
    ORDER BY b."CreatedAt", b."Id";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    GRANT SELECT, INSERT ON "BookingEvents" TO booking_app;
    GRANT USAGE ON SEQUENCE "BookingEvents_GlobalPosition_seq" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207214908_AddEventStore') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207214908_AddEventStore', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'read') THEN
            CREATE SCHEMA read;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    CREATE TABLE read."GuestBookingHistory" (
        "BookingId" uuid NOT NULL,
        "GuestId" uuid NOT NULL,
        "RoomId" integer NOT NULL,
        "HotelId" integer NOT NULL,
        "RoomNumber" character varying(10) NOT NULL,
        "RoomType" character varying(20) NOT NULL,
        "CheckIn" date NOT NULL,
        "CheckOut" date NOT NULL,
        "Nights" integer NOT NULL,
        "Status" character varying(20) NOT NULL,
        "TotalAmount" numeric(10,2) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_GuestBookingHistory" PRIMARY KEY ("BookingId"),
        CONSTRAINT "CK_GuestBookingHistory_Nights" CHECK ("Nights" >= 1),
        CONSTRAINT "CK_GuestBookingHistory_Status" CHECK ("Status" IN ('Confirmed', 'Cancelled', 'CheckedIn', 'CheckedOut')),
        CONSTRAINT "FK_GuestBookingHistory_Bookings_BookingId" FOREIGN KEY ("BookingId") REFERENCES "Bookings" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    CREATE TABLE read."RoomNightOccupancy" (
        "RoomId" integer NOT NULL,
        "Night" date NOT NULL,
        "BookingId" uuid NOT NULL,
        CONSTRAINT "PK_RoomNightOccupancy" PRIMARY KEY ("RoomId", "Night"),
        CONSTRAINT "FK_RoomNightOccupancy_Bookings_BookingId" FOREIGN KEY ("BookingId") REFERENCES "Bookings" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    CREATE INDEX "IX_GuestBookingHistory_GuestId_CheckIn_BookingId" ON read."GuestBookingHistory" ("GuestId", "CheckIn" DESC, "BookingId" DESC);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    CREATE INDEX "IX_GuestBookingHistory_GuestId_Status_CheckIn_BookingId" ON read."GuestBookingHistory" ("GuestId", "Status", "CheckIn" DESC, "BookingId" DESC);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    CREATE INDEX "IX_RoomNightOccupancy_BookingId" ON read."RoomNightOccupancy" ("BookingId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    REVOKE ALL ON SCHEMA read FROM PUBLIC;
    GRANT USAGE ON SCHEMA read TO booking_app;
    GRANT SELECT, INSERT, UPDATE ON read."GuestBookingHistory" TO booking_app;
    GRANT SELECT, INSERT, DELETE ON read."RoomNightOccupancy" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    INSERT INTO read."GuestBookingHistory"
      ("BookingId", "GuestId", "RoomId", "HotelId", "RoomNumber", "RoomType", "CheckIn", "CheckOut", "Nights",
       "Status", "TotalAmount", "CreatedAt", "UpdatedAt")
    SELECT b."Id", b."GuestId", b."RoomId", b."HotelId", r."RoomNumber", r."RoomType", b."CheckIn", b."CheckOut",
           b."CheckOut" - b."CheckIn", b."Status", b."TotalAmount", b."CreatedAt", b."UpdatedAt"
    FROM public."Bookings" b
    JOIN public."Rooms" r ON r."Id" = b."RoomId";

    INSERT INTO read."RoomNightOccupancy" ("RoomId", "Night", "BookingId")
    SELECT b."RoomId", b."CheckIn" + n.i, b."Id"
    FROM public."Bookings" b
    CROSS JOIN LATERAL generate_series(0, b."CheckOut" - b."CheckIn" - 1) AS n(i)
    WHERE b."Status" <> 'Cancelled';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    CREATE OR REPLACE FUNCTION public.available_rooms(p_hotel_id integer, p_check_in date, p_check_out date)
    RETURNS SETOF public."Rooms"
    LANGUAGE sql
    STABLE
    SECURITY INVOKER
    AS $fn$
        SELECT r.*
        FROM public."Rooms" AS r
        WHERE p_check_in < p_check_out
          AND r."HotelId" = p_hotel_id
          AND r."Status" = 'Active'
          AND NOT EXISTS (
              SELECT 1
              FROM read."RoomNightOccupancy" AS o
              WHERE o."RoomId" = r."Id"
                AND o."Night" >= p_check_in
                AND o."Night" < p_check_out
          )
    $fn$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207223526_AddReadModels') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261207223526_AddReadModels', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208141644_AddGuestErasure') THEN
    ALTER TABLE "Guests" ADD "ErasedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208141644_AddGuestErasure') THEN
    CREATE TABLE "ErasedGuests" (
        "GuestId" uuid NOT NULL,
        "ErasedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_ErasedGuests" PRIMARY KEY ("GuestId")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208141644_AddGuestErasure') THEN
    UPDATE "Guests" SET "ErasedAt" = NULL
    WHERE "Id" = '0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208141644_AddGuestErasure') THEN
    UPDATE "Guests" SET "ErasedAt" = NULL
    WHERE "Id" = '0193f1c2-9a7b-7c3d-8e5f-6a7b8c9d0e1f';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208141644_AddGuestErasure') THEN
    ALTER TABLE "Guests" ADD CONSTRAINT "CK_Guests_Erased_Anonymised" CHECK ("ErasedAt" IS NULL OR ("FirstName" = 'Erased' AND "LastName" = 'Guest' AND "Phone" = '' AND "Email" = 'erased+' || replace("Id"::text, '-', '') || '@invalid.local'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208141644_AddGuestErasure') THEN
    GRANT SELECT, INSERT ON "ErasedGuests" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208141644_AddGuestErasure') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208141644_AddGuestErasure', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208193338_AddGuestPreferences') THEN
    CREATE TABLE "GuestPreferences" (
        "GuestId" uuid NOT NULL,
        "RoomType" character varying(20),
        "Floor" character varying(20),
        "BedType" character varying(20),
        "DietaryRestrictions" text[] NOT NULL,
        "DietaryConsentAt" timestamp with time zone,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_GuestPreferences" PRIMARY KEY ("GuestId"),
        CONSTRAINT "CK_GuestPreferences_BedType" CHECK ("BedType" IS NULL OR "BedType" IN ('King', 'Queen', 'Twin')),
        CONSTRAINT "CK_GuestPreferences_Dietary_Codes" CHECK ("DietaryRestrictions" <@ ARRAY['Vegetarian', 'Vegan', 'GlutenFree', 'LactoseFree', 'NutAllergy', 'ShellfishAllergy', 'Halal', 'Kosher']::text[] AND array_position("DietaryRestrictions", NULL) IS NULL),
        CONSTRAINT "CK_GuestPreferences_Dietary_Consent" CHECK ((cardinality("DietaryRestrictions") = 0) = ("DietaryConsentAt" IS NULL)),
        CONSTRAINT "CK_GuestPreferences_Floor" CHECK ("Floor" IS NULL OR "Floor" IN ('Low', 'Middle', 'High')),
        CONSTRAINT "CK_GuestPreferences_RoomType" CHECK ("RoomType" IS NULL OR "RoomType" IN ('Standard', 'Deluxe', 'Suite')),
        CONSTRAINT "FK_GuestPreferences_Guests_GuestId" FOREIGN KEY ("GuestId") REFERENCES "Guests" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208193338_AddGuestPreferences') THEN
    GRANT SELECT, INSERT, UPDATE, DELETE ON "GuestPreferences" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208193338_AddGuestPreferences') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208193338_AddGuestPreferences', '10.0.15');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    ALTER TABLE "Bookings" DROP CONSTRAINT "FK_Bookings_Rooms_RoomId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    DROP INDEX "IX_Bookings_RoomId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    ALTER TABLE "Rooms" ADD CONSTRAINT "AK_Rooms_Id_HotelId" UNIQUE ("Id", "HotelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    CREATE TABLE "Hotels" (
        "Id" integer NOT NULL,
        "Name" character varying(100) NOT NULL,
        "City" character varying(60) NOT NULL,
        "TimeZone" character varying(64) NOT NULL,
        CONSTRAINT "PK_Hotels" PRIMARY KEY ("Id"),
        CONSTRAINT "CK_Hotels_Id" CHECK ("Id" > 0),
        CONSTRAINT "CK_Hotels_TimeZone" CHECK ("TimeZone" ~ '^[A-Za-z][A-Za-z0-9_+-]*(/[A-Za-z0-9_+-]+)*$')
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    INSERT INTO "Hotels" ("Id", "City", "Name", "TimeZone")
    VALUES (1, 'Tel Aviv', 'Grand Hotel', 'Asia/Jerusalem');
    INSERT INTO "Hotels" ("Id", "City", "Name", "TimeZone")
    VALUES (2, 'Eilat', 'Red Sea Resort', 'Asia/Jerusalem');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (13, 2, '101', 'Standard', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (14, 2, '102', 'Standard', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (15, 2, '103', 'Standard', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (16, 2, '201', 'Deluxe', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (17, 2, '202', 'Deluxe', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (18, 2, '203', 'Deluxe', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (19, 2, '301', 'Suite', 'Active');
    INSERT INTO "Rooms" ("Id", "HotelId", "RoomNumber", "RoomType", "Status")
    VALUES (20, 2, '302', 'Suite', 'Active');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    CREATE INDEX "IX_Bookings_RoomId_HotelId" ON "Bookings" ("RoomId", "HotelId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    CREATE UNIQUE INDEX "IX_Hotels_Name" ON "Hotels" ("Name");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    ALTER TABLE "Bookings" ADD CONSTRAINT "FK_Bookings_Rooms_RoomId_HotelId" FOREIGN KEY ("RoomId", "HotelId") REFERENCES "Rooms" ("Id", "HotelId") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    ALTER TABLE "Rooms" ADD CONSTRAINT "FK_Rooms_Hotels_HotelId" FOREIGN KEY ("HotelId") REFERENCES "Hotels" ("Id") ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    GRANT SELECT ON "Hotels" TO booking_app;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261208215011_AddHotels') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261208215011_AddHotels', '10.0.15');
    END IF;
END $EF$;
COMMIT;

