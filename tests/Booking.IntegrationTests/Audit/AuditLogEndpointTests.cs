using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.IntegrationTests.Persistence;

namespace Booking.IntegrationTests.Audit;

/// <summary>F-45 (B-16): <c>GET /api/audit-log</c> is Admin only and pages the audit trail newest first.</summary>
[Collection(PostgresTestGroup.Name)]
public sealed class AuditLogEndpointTests(PostgresFixture database) : IDisposable
{
    // Users in appsettings.json (Auth:DemoUsers).
    private const string Guest1UserId = "01a24f44-7d89-72b1-a435-16fd6a1413db";
    private const string StaffUserId = "01a24f44-7e0b-79ed-8169-8671286522da";

    private readonly BookingApiFactory _factory = new(database);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Admin_reads_the_trail_of_one_booking_newest_first()
    {
        var id = await CreateUpdateAndCancelAsync(D(530), D(532), D(533));
        using var admin = await _factory.CreateClientAsAsync("admin");

        var trail = await ListAsync(admin, $"?entityType=Booking&entityId={id}");

        trail.GetProperty("totalCount").GetInt32().ShouldBe(3);
        trail.GetProperty("page").GetInt32().ShouldBe(1);
        trail.GetProperty("pageSize").GetInt32().ShouldBe(50);
        var items = trail.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("action").GetString()).ShouldBe(["Cancelled", "Updated", "Created"]);
        items.ShouldAllBe(i => i.GetProperty("entityType").GetString() == "Booking" && i.GetProperty("entityId").GetString() == id.ToString());
        items.Select(i => i.GetProperty("userId").GetString()).ShouldBe([StaffUserId, StaffUserId, Guest1UserId]);
        items.ShouldAllBe(i => !string.IsNullOrWhiteSpace(i.GetProperty("correlationId").GetString()));
        items[0].GetProperty("id").GetInt64().ShouldBeGreaterThan(items[1].GetProperty("id").GetInt64());
        var changed = items[1].GetProperty("changes");
        changed.GetProperty("checkOut").GetProperty("from").GetString().ShouldBe(D(532));
        changed.GetProperty("checkOut").GetProperty("to").GetString().ShouldBe(D(533));
        changed.TryGetProperty("roomId", out _).ShouldBeFalse();
        items[2].GetProperty("changes").GetProperty("roomId").GetInt32().ShouldBe(8);
        items[0].GetProperty("changes").GetProperty("status").GetProperty("to").GetString().ShouldBe("Cancelled");
    }

    [Fact]
    public async Task Admin_pages_and_filters_by_time_window()
    {
        var id = await CreateUpdateAndCancelAsync(D(536), D(538), D(539));
        using var admin = await _factory.CreateClientAsAsync("admin");
        var entity = $"?entityType=Booking&entityId={id}";
        var all = await ListAsync(admin, entity);
        var updatedAt = all.GetProperty("items")[1].GetProperty("timestamp").GetString()!;

        var second = await ListAsync(admin, $"{entity}&page=2&pageSize=1");
        var fromUpdate = await ListAsync(admin, $"{entity}&from={Uri.EscapeDataString(updatedAt)}");
        var beforeUpdate = await ListAsync(admin, $"{entity}&to={Uri.EscapeDataString(updatedAt)}");
        var beyond = await ListAsync(admin, $"{entity}&page=9");

        Actions(second).ShouldBe(["Updated"]);
        second.GetProperty("totalCount").GetInt32().ShouldBe(3);
        Actions(fromUpdate).ShouldBe(["Cancelled", "Updated"]);
        Actions(beforeUpdate).ShouldBe(["Created"]);
        Actions(beyond).ShouldBeEmpty();
        beyond.GetProperty("totalCount").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task Unfiltered_log_holds_no_personal_data()
    {
        await CreateUpdateAndCancelAsync(D(541), D(543), D(544));
        using var admin = await _factory.CreateClientAsAsync("admin");

        using var response = await admin.GetAsync(new Uri("/api/audit-log?pageSize=100", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(Ct);
        body.ShouldNotContain("@");
        body.ShouldNotContain("Demo");
        response.Headers.Contains("X-Correlation-ID").ShouldBeTrue();
        response.Headers.CacheControl?.NoStore.ShouldBeTrue();
    }

    [Theory]
    [InlineData("staff")]
    [InlineData("guest1")]
    public async Task Staff_and_guests_are_forbidden(string username)
    {
        using var client = await _factory.CreateClientAsAsync(username);

        using var response = await client.GetAsync(new Uri("/api/audit-log", UriKind.Relative), Ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task Anonymous_callers_are_unauthorized()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/audit-log", UriKind.Relative), Ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized");
    }

    [Theory]
    [InlineData("?entityId=abc", "entityType", "required")]
    [InlineData("?entityType=Book%20ing", "entityType", "invalid_value")]
    [InlineData("?entityType=Booking&entityId=a%27b", "entityId", "invalid_value")]
    [InlineData("?entityType=Booking&entityType=Guest", "entityType", "invalid_format")]
    [InlineData("?from=2027-01-01T00:00:00", "from", "invalid_format")]
    [InlineData("?from=yesterday", "from", "invalid_format")]
    [InlineData("?from=2027-01-01", "from", "invalid_format")]
    [InlineData("?to=01/02/2027%20%2B01:00", "to", "invalid_format")]
    [InlineData("?from=2027-01-02T00:00:00Z&to=2027-01-01T00:00:00Z", "to", "invalid_value")]
    [InlineData("?from=2027-01-01T00:00:00Z&to=2027-01-01T00:00:00Z", "to", "invalid_value")]
    [InlineData("?page=0", "page", "invalid_value")]
    [InlineData("?page=10001", "page", "invalid_value")]
    [InlineData("?page=-1", "page", "invalid_format")]
    [InlineData("?pageSize=101", "pageSize", "invalid_value")]
    [InlineData("?pageSize=abc", "pageSize", "invalid_format")]
    public async Task Invalid_query_values_are_field_errors(string query, string field, string code)
    {
        using var admin = await _factory.CreateClientAsAsync("admin");

        using var response = await admin.GetAsync(new Uri($"/api/audit-log{query}", UriKind.Relative), Ct);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, "validation_failed");
        problem.GetProperty("errorCodes").GetProperty(field)[0].GetString().ShouldBe(code);
    }

    /// <summary>guest1 books room 8, staff extends the stay by a night and then cancels it: three audit rows.</summary>
    private async Task<Guid> CreateUpdateAndCancelAsync(string checkIn, string checkOut, string newCheckOut)
    {
        using var guest = await _factory.CreateClientAsAsync("guest1");
        using var staff = await _factory.CreateClientAsAsync("staff");
        Guid id;
        using (var created = await guest.PostAsJsonAsync("/api/bookings", new { roomId = 8, checkIn, checkOut }, Ct))
        {
            created.StatusCode.ShouldBe(HttpStatusCode.Created);
            id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        }

        using (var updated = await staff.PutAsJsonAsync($"/api/bookings/{id}", new { roomId = 8, checkIn, checkOut = newCheckOut }, Ct))
        {
            updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var cancelled = await staff.DeleteAsync(new Uri($"/api/bookings/{id}", UriKind.Relative), Ct))
        {
            cancelled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        return id;
    }

    private static async Task<JsonElement> ListAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync(new Uri($"/api/audit-log{query}", UriKind.Relative), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<string?> Actions(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("action").GetString())];

    /// <summary>A date <paramref name="days"/> after today, inside the 18-month booking horizon.</summary>
    private static string D(int days) =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe(code);
        return problem;
    }
}
