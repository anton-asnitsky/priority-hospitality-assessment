using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Booking.Api.Auth;
using Booking.Infrastructure.Persistence;
using Booking.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.IntegrationTests.Auth;

/// <summary>
/// F-45 (B-16, ADR 0014): the Guest / Staff / Admin matrix end to end. Staff and Admin view and edit any booking
/// and any guest's history; a Guest reaches only their own records; only Admin reads the audit log.
/// </summary>
[Collection(PostgresTestGroup.Name)]
public sealed class RoleMatrixTests(PostgresFixture database) : IDisposable
{
    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("staff", 525)]
    [InlineData("admin", 528)]
    public async Task Staff_and_admin_view_edit_and_cancel_any_guests_booking(string username, int day)
    {
        var id = await GuestBooksAsync("guest1", roomId: 9, D(day), D(day + 1));
        using var client = await _factory.CreateClientAsAsync(username);

        using var read = await client.GetAsync(BookingUrl(id), Ct);
        using var edit = await client.PutAsJsonAsync(BookingUrl(id), new { roomId = 9, checkIn = D(day), checkOut = D(day + 2) }, Ct);
        using var history = await client.GetAsync(new Uri($"/api/guests/{SeedData.DemoGuest1Id}/bookings", UriKind.Relative), Ct);
        using var cancel = await client.DeleteAsync(BookingUrl(id), Ct);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await read.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("guestId").GetGuid().ShouldBe(SeedData.DemoGuest1Id);
        edit.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await edit.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("checkOut").GetString().ShouldBe(D(day + 2));
        history.StatusCode.ShouldBe(HttpStatusCode.OK);
        cancel.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("staff", 532)]
    [InlineData("admin", 534)]
    public async Task Staff_and_admin_book_on_behalf_of_a_guest(string username, int day)
    {
        using var client = await _factory.CreateClientAsAsync(username);

        using var response = await client.PostAsJsonAsync(
            "/api/bookings", new { roomId = 9, checkIn = D(day), checkOut = D(day + 1), guestId = SeedData.DemoGuest2Id }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("guestId").GetGuid().ShouldBe(SeedData.DemoGuest2Id);
    }

    [Fact]
    public async Task A_guest_cannot_view_edit_or_cancel_another_guests_booking()
    {
        var id = await GuestBooksAsync("guest1", roomId: 9, D(537), D(538));
        using var other = await _factory.CreateClientAsAsync("guest2");

        using var read = await other.GetAsync(BookingUrl(id), Ct);
        using var edit = await other.PutAsJsonAsync(BookingUrl(id), new { roomId = 9, checkIn = D(537), checkOut = D(539) }, Ct);
        using var cancel = await other.DeleteAsync(BookingUrl(id), Ct);
        using var history = await other.GetAsync(new Uri($"/api/guests/{SeedData.DemoGuest1Id}/bookings", UriKind.Relative), Ct);
        using var onBehalf = await other.PostAsJsonAsync(
            "/api/bookings", new { roomId = 9, checkIn = D(540), checkOut = D(541), guestId = SeedData.DemoGuest1Id }, Ct);

        foreach (var response in new[] { read, edit, cancel, history, onBehalf })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString().ShouldBe("forbidden");
        }

        await using var context = database.CreateAppContext();
        context.Bookings.Single(b => b.Id == id).CheckOut.ShouldBe(DateOnly.ParseExact(D(538), "yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("guest1", HttpStatusCode.Forbidden)]
    [InlineData("staff", HttpStatusCode.Forbidden)]
    [InlineData("admin", HttpStatusCode.OK)]
    public async Task Only_admin_reads_the_audit_log(string username, HttpStatusCode expected)
    {
        using var client = await _factory.CreateClientAsAsync(username);

        using var response = await client.GetAsync(new Uri("/api/audit-log?pageSize=1", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(expected);
    }

    /// <summary>
    /// Every mapped endpoint declares its access explicitly and matches the ADR 0014 matrix, so a new endpoint
    /// fails here until its policy is chosen (ADR 0014 consequences: "a route x role matrix test"). Middleware
    /// branches (<c>app.Map</c>) are not endpoints and are out of scope.
    /// </summary>
    [Fact]
    public void Every_endpoint_has_the_policy_of_the_access_matrix()
    {
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["POST /api/auth/token"] = Anonymous,
            ["GET /.well-known/jwks.json"] = Anonymous,
            ["GET /api/rooms/availability"] = Anonymous,
            // F-72: the hotel catalogue for the search page, public reference data.
            ["GET /api/hotels"] = Anonymous,
            ["POST /api/bookings"] = AuthPolicies.GuestOrAbove,
            ["GET /api/bookings/{id}"] = AuthPolicies.GuestOrAbove,
            ["PUT /api/bookings/{id}"] = AuthPolicies.GuestOrAbove,
            ["DELETE /api/bookings/{id}"] = AuthPolicies.GuestOrAbove,
            ["GET /api/guests/{id}/bookings"] = AuthPolicies.GuestOrAbove,
            // F-62: self or Admin, checked in the use cases (GuestPrivacyAccess).
            ["GET /api/guests/{id}/export"] = AuthPolicies.GuestOrAbove,
            ["DELETE /api/guests/{id}"] = AuthPolicies.GuestOrAbove,
            // F-70: self reads and writes, Staff (guest with a booking) and Admin read; checked in the use cases.
            ["GET /api/guests/{id}/preferences"] = AuthPolicies.GuestOrAbove,
            ["PUT /api/guests/{id}/preferences"] = AuthPolicies.GuestOrAbove,
            ["GET /api/audit-log"] = AuthPolicies.AdminOnly,
            // F-66: the SignalR hub (negotiate + WebSocket); groups come from the token (ADR 0014 section 5).
            ["* /hubs/bookings/negotiate"] = AuthPolicies.GuestOrAbove,
            ["* /hubs/bookings"] = AuthPolicies.GuestOrAbove,
            // F-52: service-to-service (ADR 0014 section 6); never routed by the gateway.
            ["POST /internal/auth/token"] = Anonymous,
            ["GET /internal/guests/{id}/contact"] = "Internal.GuestsContact",
            ["GET /internal/rooms"] = "Internal.RoomsRead",
            ["* /health/live"] = Anonymous,
            ["* /health/ready"] = Anonymous,

            // Development only (tests run as Development); production answers /swagger like any unknown path.
            ["GET /swagger/v1/openapi.yaml"] = Anonymous,
        };

        var actual = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => (Key: $"{method} {Route(e)}", Access: Access(e))))
            .ToDictionary(e => e.Key, e => e.Access, StringComparer.Ordinal);

        actual.ShouldBe(expected, ignoreOrder: true);
    }

    private const string Anonymous = "anonymous";

    /// <summary>The route as the contract writes it: leading slash, no constraints (<c>{id:guid}</c> -> <c>{id}</c>).</summary>
    private static string Route(RouteEndpoint endpoint) =>
        "/" + Regex.Replace(endpoint.RoutePattern.RawText!.TrimStart('/'), "{([A-Za-z]+):[^}]+}", "{$1}");

    /// <summary><c>anonymous</c>, the single named policy, or <c>fallback</c> when the endpoint declares nothing.</summary>
    private static string Access(Endpoint endpoint)
    {
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return Anonymous;
        }

        var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).Distinct().ToList();
        return policies.Count == 1 && policies[0] is { } policy ? policy : $"fallback({string.Join(',', policies)})";
    }

    private async Task<Guid> GuestBooksAsync(string username, int roomId, string checkIn, string checkOut)
    {
        using var guest = await _factory.CreateClientAsAsync(username);
        using var response = await guest.PostAsJsonAsync("/api/bookings", new { roomId, checkIn, checkOut }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static Uri BookingUrl(Guid id) => new($"/api/bookings/{id}", UriKind.Relative);

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
