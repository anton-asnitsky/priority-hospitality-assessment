using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Api.Auth;
using Booking.Domain.Guests;
using Booking.IntegrationTests.Internal;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Booking.IntegrationTests.Guests;

/// <summary>
/// F-62 (B-17, ADR 0015): <c>GET /api/guests/{id}/export</c> and <c>DELETE /api/guests/{id}</c> against PostgreSQL. Each
/// test erases a guest of its own, signed in as an extra demo user, so the seeded demo guests stay intact.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class GuestPrivacyEndpointTests(PostgresFixture database)
{
    /// <summary>Room 12 is free on days 400-419 in the other tests; days stay inside the 18-month horizon.</summary>
    private const int RoomId = 12;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_guest_downloads_their_data_as_json()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new PrivacyApiFactory(database, guestId);
        using var guest = await factory.CreateClientAsAsync(PrivacyApiFactory.Username);
        var bookingId = await BookAsync(guest, D(400), D(401));

        using var response = await guest.GetAsync(ExportUrl(guestId), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        var disposition = response.Content.Headers.ContentDisposition ?? ContentDispositionHeaderValue.Parse(response.Headers.GetValues("Content-Disposition").Single());
        disposition.DispositionType.ShouldBe("attachment");
        disposition.FileName!.Trim('"').ShouldBe($"guest-export-{DateTime.UtcNow:yyyy-MM-dd}.json");
        var export = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        export.GetProperty("schemaVersion").GetString().ShouldBe("1");
        export.GetProperty("guest").GetProperty("email").GetString().ShouldBe(TestGuests.Email(guestId));
        export.GetProperty("guest").GetProperty("firstName").GetString().ShouldBe(TestGuests.FirstName);
        export.GetProperty("guest").GetProperty("erasedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        export.GetProperty("bookings").EnumerateArray().Select(b => b.GetProperty("id").GetGuid()).ShouldBe([bookingId]);
        export.GetProperty("preferences").ValueKind.ShouldBe(JsonValueKind.Null);
        export.GetProperty("loyalty").ValueKind.ShouldBe(JsonValueKind.Null);
        var activity = export.GetProperty("activity").EnumerateArray().ShouldHaveSingleItem();
        activity.GetProperty("action").GetString().ShouldBe("BookingCreated");
        activity.GetProperty("entityType").GetString().ShouldBe("Booking");
        activity.GetProperty("entityId").GetString().ShouldBe(bookingId.ToString());
        activity.GetProperty("actorRole").GetString().ShouldBe("Guest");
        // Staff identities are third-party data: roles only, never a user id.
        (await response.Content.ReadAsStringAsync(Ct)).ShouldNotContain(PrivacyApiFactory.UserId.ToString());
    }

    [Fact]
    public async Task Only_the_guest_and_admins_reach_a_guests_export_and_erasure()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new PrivacyApiFactory(database, guestId);
        using var staff = await factory.CreateClientAsAsync("staff");
        using var otherGuest = await factory.CreateClientAsAsync("guest2");
        using var admin = await factory.CreateClientAsAsync("admin");

        foreach (var client in new[] { staff, otherGuest })
        {
            using var export = await client.GetAsync(ExportUrl(guestId), Ct);
            using var erase = await TestGuests.EraseAsync(client, guestId, Ct);
            export.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            erase.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using var adminExport = await admin.GetAsync(ExportUrl(guestId), Ct);
        using var unknown = await admin.GetAsync(ExportUrl(Guid.CreateVersion7()), Ct);
        adminExport.StatusCode.ShouldBe(HttpStatusCode.OK);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await unknown.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("guest_not_found");
        await using var context = database.CreateAppContext();
        (await context.Guests.SingleAsync(g => g.Id == guestId, Ct)).IsErased.ShouldBeFalse();
    }

    [Fact]
    public async Task A_fourth_export_within_the_hour_is_429()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new PrivacyApiFactory(database, guestId);
        using var guest = await factory.CreateClientAsAsync(PrivacyApiFactory.Username);

        for (var i = 0; i < 3; i++)
        {
            using var allowed = await guest.GetAsync(ExportUrl(guestId), Ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var limited = await guest.GetAsync(ExportUrl(guestId), Ct);
        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task Erasure_anonymises_the_guest_keeps_bookings_and_ends_their_access()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new ServicePrivacyApiFactory(database, guestId);
        using var guest = await factory.CreateClientAsAsync(PrivacyApiFactory.Username);
        var bookingId = await BookAsync(guest, D(403), D(405));

        using var unconfirmedRequest = EraseRequest(guestId, new { confirm = "erase" });
        using (var unconfirmed = await guest.SendAsync(unconfirmedRequest, Ct))
        {
            unconfirmed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await unconfirmed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errorCodes").GetProperty("confirm")[0].GetString().ShouldBe("invalid_value");
        }

        using (var active = await TestGuests.EraseAsync(guest, guestId, Ct))
        {
            active.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await active.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("guest_has_active_bookings");
        }

        using (var cancel = await guest.DeleteAsync(new Uri($"/api/bookings/{bookingId}", UriKind.Relative), Ct))
        {
            cancel.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using (var erased = await TestGuests.EraseAsync(guest, guestId, Ct))
        {
            erased.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // The row holds no personal data; the booking keeps the pseudonymous id (ADR 0015 step 5).
        await using (var context = database.CreateAppContext())
        {
            var row = await context.Guests.AsNoTracking().SingleAsync(g => g.Id == guestId, Ct);
            row.FirstName.ShouldBe(Guest.ErasedFirstName);
            row.LastName.ShouldBe(Guest.ErasedLastName);
            row.Email.ShouldBe(Guest.ErasedEmail(guestId));
            row.Phone.ShouldBeEmpty();
            row.ErasedAt.ShouldNotBeNull();
            (await context.ErasedGuests.AnyAsync(t => t.GuestId == guestId, Ct)).ShouldBeTrue();
            (await context.Bookings.SingleAsync(b => b.Id == bookingId, Ct)).GuestId.ShouldBe(guestId);
            var stored = await context.BookingEvents.AsNoTracking().SingleAsync(e => e.StreamId == GuestEvents.StreamId(guestId), Ct);
            stored.EventType.ShouldBe("GuestErased");
            stored.Data.ShouldNotContain(TestGuests.FirstName);
            stored.Data.ShouldNotContain("@", Case.Sensitive);
            var audit = await context.AuditLog.AsNoTracking().SingleAsync(a => a.EntityType == "Guest" && a.EntityId == guestId.ToString(), Ct);
            audit.Action.ShouldBe("Erased");
            audit.EventId.ShouldBe(stored.EventId);
            audit.Changes.ShouldNotBeNull().ShouldContain("firstName");
            audit.Changes.ShouldNotContain(TestGuests.FirstName);
        }

        // ADR 0015 step 4: the token is refused, the demo login is disabled, notifications are skipped.
        using (var oldToken = await guest.GetAsync(new Uri($"/api/guests/{guestId}/bookings", UriKind.Relative), Ct))
        {
            oldToken.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var anonymous = factory.CreateClient();
        using (var signIn = await anonymous.PostAsJsonAsync(
            "/api/auth/token", new { username = PrivacyApiFactory.Username, password = $"{PrivacyApiFactory.Username}-demo" }, Ct))
        {
            signIn.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await signIn.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("invalid_credentials");
        }

        using (var contact = await ContactAsync(anonymous, guestId))
        {
            contact.StatusCode.ShouldBe(HttpStatusCode.Gone);
            (await contact.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("guest_erased");
        }

        // Idempotent; an admin still sees the anonymised record.
        using var admin = await factory.CreateClientAsAsync("admin");
        using (var again = await TestGuests.EraseAsync(admin, guestId, Ct))
        {
            again.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        using var export = await admin.GetAsync(ExportUrl(guestId), Ct);
        var body = await export.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("guest").GetProperty("email").GetString().ShouldBe(Guest.ErasedEmail(guestId));
        body.GetProperty("activity").EnumerateArray().Select(a => a.GetProperty("action").GetString())
            .ShouldBe(["BookingCreated", "BookingCancelled", "GuestErased"]);
        await using var after = database.CreateAppContext();
        (await after.BookingEvents.CountAsync(e => e.StreamId == GuestEvents.StreamId(guestId), Ct)).ShouldBe(1, "a second erasure records nothing");
    }

    [Fact]
    public async Task Concurrent_erasures_both_answer_204_and_staff_cannot_book_for_an_erased_guest()
    {
        var guestId = await TestGuests.InsertAsync(database, Ct);
        using var factory = new PrivacyApiFactory(database, guestId);
        using var admin = await factory.CreateClientAsAsync("admin");
        using var staff = await factory.CreateClientAsAsync("staff");

        var erasures = await Task.WhenAll(TestGuests.EraseAsync(admin, guestId, Ct), TestGuests.EraseAsync(admin, guestId, Ct));
        using var booking = await staff.PostAsJsonAsync(
            "/api/bookings", new { roomId = RoomId, checkIn = D(407), checkOut = D(408), guestId }, Ct);

        erasures.Select(r => r.StatusCode).ShouldBe([HttpStatusCode.NoContent, HttpStatusCode.NoContent]);
        foreach (var response in erasures)
        {
            response.Dispose();
        }

        booking.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await booking.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("guest_not_found");
        await using var context = database.CreateAppContext();
        (await context.BookingEvents.CountAsync(e => e.StreamId == GuestEvents.StreamId(guestId), Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task A_booking_racing_an_erasure_never_leaves_an_erased_guest_with_an_active_booking()
    {
        using var factory = new PrivacyApiFactory(database, Guid.CreateVersion7());
        using var admin = await factory.CreateClientAsAsync("admin");
        for (var round = 0; round < 5; round++)
        {
            var guestId = await TestGuests.InsertAsync(database, Ct);
            var day = 410 + (round * 2);

            var book = admin.PostAsJsonAsync("/api/bookings", new { roomId = RoomId, checkIn = D(day), checkOut = D(day + 1), guestId }, Ct);
            var erase = TestGuests.EraseAsync(admin, guestId, Ct);
            using var booked = await book;
            using var erased = await erase;

            // Either the booking came first (erasure refused) or the erasure did (booking refused); never both.
            (booked.StatusCode, erased.StatusCode).ShouldBeOneOf(
                (HttpStatusCode.Created, HttpStatusCode.Conflict),
                (HttpStatusCode.NotFound, HttpStatusCode.NoContent));
            await using var context = database.CreateAppContext();
            var isErased = (await context.Guests.AsNoTracking().SingleAsync(g => g.Id == guestId, Ct)).IsErased;
            var hasBooking = await context.Bookings.AnyAsync(b => b.GuestId == guestId, Ct);
            (isErased && hasBooking).ShouldBeFalse();
            if (hasBooking)
            {
                using var cancel = await admin.DeleteAsync(new Uri($"/api/bookings/{(await context.Bookings.SingleAsync(b => b.GuestId == guestId, Ct)).Id}", UriKind.Relative), Ct);
                cancel.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            }
        }
    }

    private static async Task<HttpResponseMessage> ContactAsync(HttpClient client, Guid guestId)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "notification",
            ["client_secret"] = InternalApiTests.NotificationSecret,
        });
        using var token = await client.PostAsync(new Uri("/internal/auth/token", UriKind.Relative), form, Ct);
        token.StatusCode.ShouldBe(HttpStatusCode.OK);
        var accessToken = (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("access_token").GetString();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/internal/guests/{guestId}/contact", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<Guid> BookAsync(HttpClient client, string checkIn, string checkOut)
    {
        using var response = await client.PostAsJsonAsync("/api/bookings", new { roomId = RoomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static HttpRequestMessage EraseRequest(Guid guestId, object body) =>
        new(HttpMethod.Delete, new Uri($"/api/guests/{guestId}", UriKind.Relative)) { Content = JsonContent.Create(body) };

    private static Uri ExportUrl(Guid guestId) => new($"/api/guests/{guestId}/export", UriKind.Relative);

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The API with one extra Guest demo user, <see cref="Username"/>, for a guest the test inserted.</summary>
    internal class PrivacyApiFactory(PostgresFixture database, Guid guestId) : BookingApiFactory(database)
    {
        public const string Username = "privacy";
        public static readonly Guid UserId = Guid.Parse("01a24f44-0000-7000-8000-00000000f062");

        private static readonly string PasswordHash = new PasswordHasher<DemoUser>().HashPassword(new DemoUser(), $"{Username}-demo");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Auth:DemoUsers:5:Username", Username);
            builder.UseSetting("Auth:DemoUsers:5:PasswordHash", PasswordHash);
            builder.UseSetting("Auth:DemoUsers:5:UserId", UserId.ToString());
            builder.UseSetting("Auth:DemoUsers:5:Role", "Guest");
            builder.UseSetting("Auth:DemoUsers:5:GuestId", guestId.ToString());
        }
    }

    /// <summary>Also the notification client, to read the internal contact endpoint.</summary>
    private sealed class ServicePrivacyApiFactory(PostgresFixture database, Guid guestId) : PrivacyApiFactory(database, guestId)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ServiceAuth:Clients:notification:SecretSha256", InternalApiTests.Sha256(InternalApiTests.NotificationSecret));
            builder.UseSetting("ServiceAuth:Clients:notification:Scopes:0", "guests.contact");
        }
    }
}

/// <summary>F-62 test guests: inserted per test, so an erasure never touches the seeded demo guests.</summary>
internal static class TestGuests
{
    public const string FirstName = "Privacy";

    public static string Email(Guid guestId) => $"privacy-{guestId:N}@grandhotel.example";

    public static async Task<Guid> InsertAsync(PostgresFixture database, CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        await using var owner = database.CreateMigratorContext();
        owner.Guests.Add(Guest.Create(id, FirstName, "Tester", Email(id), "+1-202-555-0162"));
        await owner.SaveChangesAsync(cancellationToken);
        return id;
    }

    public static async Task<HttpResponseMessage> EraseAsync(HttpClient client, Guid guestId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri($"/api/guests/{guestId}", UriKind.Relative))
        {
            Content = JsonContent.Create(new { confirm = "ERASE" }),
        };
        return await client.SendAsync(request, cancellationToken);
    }
}
