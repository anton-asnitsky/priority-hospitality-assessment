using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Booking.IntegrationTests.Guests;

/// <summary>
/// F-70 (B-08): <c>GET/PUT /api/guests/{id}/preferences</c> against PostgreSQL. Each test uses a guest of its own,
/// signed in as an extra demo user, so the seeded demo guests keep no preferences.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class GuestPreferencesEndpointTests(PostgresFixture database)
{
    /// <summary>Room 12 on days 440-459: free in the other tests; inside the 18-month horizon.</summary>
    private const int RoomId = 12;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly object Full = new
    {
        roomType = "Suite",
        floor = "High",
        bedType = "King",
        dietaryRestrictions = new[] { "NutAllergy", "Vegetarian" },
        dietaryConsent = true,
    };

    [Fact]
    public async Task A_guest_saves_their_preferences_and_staff_see_them_once_the_guest_has_a_booking()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new GuestPrivacyEndpointTests.PrivacyApiFactory(database, guestId);
        using var guest = await factory.CreateClientAsAsync(GuestPrivacyEndpointTests.PrivacyApiFactory.Username);
        using var staff = await factory.CreateClientAsAsync("staff");
        using var admin = await factory.CreateClientAsAsync("admin");

        using (var empty = await guest.GetAsync(Url(guestId), Ct))
        {
            empty.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await empty.Content.ReadFromJsonAsync<JsonElement>(Ct);
            body.GetProperty("roomType").ValueKind.ShouldBe(JsonValueKind.Null);
            body.GetProperty("dietaryRestrictions").GetArrayLength().ShouldBe(0);
            body.GetProperty("updatedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        }

        using (var saved = await guest.PutAsJsonAsync(Url(guestId), Full, Ct))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.OK);
            saved.Headers.CacheControl!.NoStore.ShouldBeTrue();
            var body = await saved.Content.ReadFromJsonAsync<JsonElement>(Ct);
            body.GetProperty("guestId").GetGuid().ShouldBe(guestId);
            body.GetProperty("roomType").GetString().ShouldBe("Suite");
            body.GetProperty("floor").GetString().ShouldBe("High");
            body.GetProperty("bedType").GetString().ShouldBe("King");
            Codes(body).ShouldBe(["Vegetarian", "NutAllergy"]);
            body.GetProperty("dietaryConsentAt").ValueKind.ShouldBe(JsonValueKind.String);
        }

        // Staff see special-category data only for a guest with a current or recent stay (ADR 0014: "own hotel
        // bookings"); a cancelled booking does not count.
        using (var beforeBooking = await staff.GetAsync(Url(guestId), Ct))
        {
            await ShouldBeProblemAsync(beforeBooking, HttpStatusCode.Forbidden, "forbidden");
        }

        using (var cancelledBooking = await guest.PostAsJsonAsync("/api/bookings", new { roomId = RoomId, checkIn = D(445), checkOut = D(446) }, Ct))
        {
            cancelledBooking.StatusCode.ShouldBe(HttpStatusCode.Created);
            var cancelledId = (await cancelledBooking.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
            using var cancel = await guest.DeleteAsync(new Uri($"/api/bookings/{cancelledId}", UriKind.Relative), Ct);
            cancel.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using (var onlyCancelled = await staff.GetAsync(Url(guestId), Ct))
        {
            await ShouldBeProblemAsync(onlyCancelled, HttpStatusCode.Forbidden, "forbidden");
        }

        using (var booked = await guest.PostAsJsonAsync("/api/bookings", new { roomId = RoomId, checkIn = D(440), checkOut = D(441) }, Ct))
        {
            booked.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        foreach (var reader in new[] { guest, staff, admin })
        {
            using var read = await reader.GetAsync(Url(guestId), Ct);
            read.StatusCode.ShouldBe(HttpStatusCode.OK);
            read.Headers.CacheControl!.NoStore.ShouldBeTrue();
            var body = await read.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Codes(body).ShouldBe(["Vegetarian", "NutAllergy"]);
            // API3: only the guest sees when they consented.
            body.GetProperty("dietaryConsentAt").ValueKind.ShouldBe(reader == guest ? JsonValueKind.String : JsonValueKind.Null);
        }

        // The GDPR export carries them (ADR 0015).
        using var export = await guest.GetAsync(new Uri($"/api/guests/{guestId}/export", UriKind.Relative), Ct);
        var preferences = (await export.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("preferences");
        preferences.GetProperty("roomType").GetString().ShouldBe("Suite");
        Codes(preferences).ShouldBe(["Vegetarian", "NutAllergy"]);
    }

    [Fact]
    public async Task Saving_nothing_removes_the_row_and_clears_the_consent()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new GuestPrivacyEndpointTests.PrivacyApiFactory(database, guestId);
        using var guest = await factory.CreateClientAsAsync(GuestPrivacyEndpointTests.PrivacyApiFactory.Username);
        using (var saved = await guest.PutAsJsonAsync(Url(guestId), Full, Ct))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var roomOnly = await guest.PutAsJsonAsync(Url(guestId), new { roomType = "Deluxe" }, Ct))
        {
            var body = await roomOnly.Content.ReadFromJsonAsync<JsonElement>(Ct);
            body.GetProperty("roomType").GetString().ShouldBe("Deluxe");
            body.GetProperty("floor").ValueKind.ShouldBe(JsonValueKind.Null);
            Codes(body).ShouldBeEmpty();
            body.GetProperty("dietaryConsentAt").ValueKind.ShouldBe(JsonValueKind.Null);
        }

        using (var cleared = await guest.PutAsJsonAsync(Url(guestId), new { }, Ct))
        {
            cleared.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await cleared.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("updatedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        }

        await using var context = database.CreateAppContext();
        (await context.GuestPreferences.AnyAsync(p => p.GuestId == guestId, Ct)).ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"dietaryRestrictions":["Halal"]}""", "dietaryConsent", "consent_required")]
    [InlineData("""{"dietaryRestrictions":["Halal"],"dietaryConsent":false}""", "dietaryConsent", "consent_required")]
    [InlineData("""{"dietaryRestrictions":["no pork please"],"dietaryConsent":true}""", "dietaryRestrictions", "invalid_value")]
    [InlineData("""{"dietaryRestrictions":["Vegan","vegan"],"dietaryConsent":true}""", "dietaryRestrictions", "invalid_value")]
    [InlineData("""{"dietaryRestrictions":[null],"dietaryConsent":true}""", "dietaryRestrictions", "invalid_value")]
    [InlineData("""{"roomType":"Penthouse"}""", "roomType", "invalid_value")]
    [InlineData("""{"floor":"7"}""", "floor", "invalid_value")]
    [InlineData("""{"bedType":"Water"}""", "bedType", "invalid_value")]
    [InlineData("""{"dietaryRestrictions":["Vegan","Vegan","Vegan","Vegan","Vegan","Vegan","Vegan","Vegan","Vegan"],"dietaryConsent":true}""", "dietaryRestrictions", "invalid_value")]
    public async Task Free_text_unknown_codes_and_dietary_data_without_consent_are_400(string json, string field, string code)
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new GuestPrivacyEndpointTests.PrivacyApiFactory(database, guestId);
        using var guest = await factory.CreateClientAsAsync(GuestPrivacyEndpointTests.PrivacyApiFactory.Username);
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        using var response = await guest.PutAsync(Url(guestId), content, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("errorCodes").GetProperty(field)[0].GetString().ShouldBe(code);
        await using var context = database.CreateAppContext();
        (await context.GuestPreferences.AnyAsync(p => p.GuestId == guestId, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Only_the_guest_writes_and_other_guests_read_nothing()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new GuestPrivacyEndpointTests.PrivacyApiFactory(database, guestId);
        using var staff = await factory.CreateClientAsAsync("staff");
        using var admin = await factory.CreateClientAsAsync("admin");
        using var otherGuest = await factory.CreateClientAsAsync("guest2");
        using var anonymous = factory.CreateClient();

        foreach (var client in new[] { staff, admin, otherGuest })
        {
            using var write = await client.PutAsJsonAsync(Url(guestId), Full, Ct);
            await ShouldBeProblemAsync(write, HttpStatusCode.Forbidden, "forbidden");
        }

        // Another guest gets 403 whether or not the id exists: no existence oracle.
        using (var other = await otherGuest.GetAsync(Url(guestId), Ct))
        {
            await ShouldBeProblemAsync(other, HttpStatusCode.Forbidden, "forbidden");
        }

        using (var unknownForGuest = await otherGuest.GetAsync(Url(Guid.CreateVersion7()), Ct))
        {
            await ShouldBeProblemAsync(unknownForGuest, HttpStatusCode.Forbidden, "forbidden");
        }

        using (var unknownForAdmin = await admin.GetAsync(Url(Guid.CreateVersion7()), Ct))
        {
            await ShouldBeProblemAsync(unknownForAdmin, HttpStatusCode.NotFound, "guest_not_found");
        }

        // Staff get the same 403 for an unknown id as for a guest without a stay.
        using (var unknownForStaff = await staff.GetAsync(Url(Guid.CreateVersion7()), Ct))
        {
            await ShouldBeProblemAsync(unknownForStaff, HttpStatusCode.Forbidden, "forbidden");
        }

        using (var noToken = await anonymous.GetAsync(Url(guestId), Ct))
        {
            noToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        await using var context = database.CreateAppContext();
        (await context.GuestPreferences.AnyAsync(p => p.GuestId == guestId, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Erasure_deletes_the_preferences()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new GuestPrivacyEndpointTests.PrivacyApiFactory(database, guestId);
        using var guest = await factory.CreateClientAsAsync(GuestPrivacyEndpointTests.PrivacyApiFactory.Username);
        using var admin = await factory.CreateClientAsAsync("admin");
        using (var saved = await guest.PutAsJsonAsync(Url(guestId), Full, Ct))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var erased = await TestGuests.EraseAsync(guest, guestId, Ct))
        {
            erased.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        await using (var context = database.CreateAppContext())
        {
            (await context.GuestPreferences.AnyAsync(p => p.GuestId == guestId, Ct)).ShouldBeFalse();
        }

        // An erased guest is unknown to the preferences, as to the booking history.
        using var read = await admin.GetAsync(Url(guestId), Ct);
        await ShouldBeProblemAsync(read, HttpStatusCode.NotFound, "guest_not_found");
    }

    [Theory]
    [InlineData("""ARRAY['no pork please']""", "now()", "CK_GuestPreferences_Dietary_Codes")]
    [InlineData("""ARRAY[NULL]::text[]""", "now()", "CK_GuestPreferences_Dietary_Codes")]
    [InlineData("""ARRAY['Vegan']""", "NULL", "CK_GuestPreferences_Dietary_Consent")]
    [InlineData("""ARRAY[]::text[]""", "now()", "CK_GuestPreferences_Dietary_Consent")]
    public async Task The_database_refuses_free_text_and_dietary_data_without_consent(string dietary, string consentAt, string constraint)
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Ct);
        // Values are test constants; the guest id is a parameter.
#pragma warning disable CA2100
        await using var command = new NpgsqlCommand(
            $"""INSERT INTO "GuestPreferences" ("GuestId", "DietaryRestrictions", "DietaryConsentAt", "UpdatedAt") VALUES (@id, {dietary}, {consentAt}, now())""",
            connection);
#pragma warning restore CA2100
        command.Parameters.AddWithValue("id", guestId);

        var error = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        error.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
        error.ConstraintName.ShouldBe(constraint);
    }

    private static string?[] Codes(JsonElement body) =>
        body.GetProperty("dietaryRestrictions").EnumerateArray().Select(c => c.GetString()).ToArray();

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe(code);
    }

    private static Uri Url(Guid guestId) => new($"/api/guests/{guestId}/preferences", UriKind.Relative);

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
