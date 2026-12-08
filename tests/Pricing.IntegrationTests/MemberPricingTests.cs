using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Pricing.IntegrationTests;

/// <summary>
/// F-71 part 2 end to end: <c>LoyaltyTierChanged</c> over RabbitMQ builds <c>MemberTiers</c>, and a quote with
/// <c>guestId</c> gets the tier discount only with booking-api's token. Everyone else, the guest included, gets the
/// public price (services.md 6.2), and <c>GuestErased</c> forgets the tier for good.
/// </summary>
[Collection(PricingTestGroup.Name)]
public sealed class MemberPricingTests(PricingFixture fixture) : IAsyncLifetime
{
    private const string Stay = "roomType=Deluxe&checkin=2028-05-10&checkout=2028-05-12";

    private readonly PricingApiFactory _api = new(fixture, members: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _ = _api.Services;
        var consumer = _api.Services.GetRequiredService<ConsumerHostStatus>();
        for (var i = 0; i < 200 && !consumer.Consuming; i++)
        {
            await Task.Delay(100, Ct);
        }

        consumer.Consuming.ShouldBeTrue($"pricing-api did not start consuming ({consumer.LastError})");
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Booking_apis_token_gets_the_members_tier_discount()
    {
        var guest = await MemberAsync("Gold");

        var (rates, rules) = await QuoteAsync(TestTokens.Service(), guest);

        rates.ShouldBe([95m, 95m]);
        rules.ShouldBe(["loyalty:Gold", "loyalty:Gold"]);
    }

    [Fact]
    public async Task Anyone_else_gets_the_public_price_so_the_tier_is_not_revealed()
    {
        var guest = await MemberAsync("Silver");

        foreach (var token in new string?[]
        {
            null,
            TestTokens.Guest(guest),
            TestTokens.Guest(Guid.CreateVersion7()),
            TestTokens.Staff(),
            TestTokens.Service(audience: TestTokens.UserAudience),
            TestTokens.Service(scope: "rooms.read"),
            TestTokens.Service(audience: "booking-internal"),
            TestTokens.Service(otherKey: true),
            TestTokens.Service(lifetime: TimeSpan.FromMinutes(-10)),
            "not-a-jwt",
        })
        {
            var (rates, rules) = await QuoteAsync(token, guest);
            rates.ShouldBe([100m, 100m], $"token: {token}");
            rules.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task A_stale_tier_change_does_not_overwrite_a_newer_one()
    {
        var guest = await MemberAsync("Gold", version: 3);

        await fixture.PublishTierChangedAsync(guest, "Silver", 2, Ct);
        await fixture.PublishTierChangedAsync(guest, "Platinum", 4, Ct);
        await WaitForAsync(guest, m => m.StreamVersion == 4);

        (await QuoteAsync(TestTokens.Service(), guest)).Rates.ShouldBe([90m, 90m]);
    }

    [Fact]
    public async Task An_erased_guest_loses_the_tier_for_good()
    {
        var guest = await MemberAsync("Gold");

        await fixture.PublishGuestErasedAsync(guest, Ct);
        await WaitForAsync(guest, m => m.Erased);
        // A tier change still in loyalty's outbox arrives after the erasure.
        await fixture.PublishTierChangedAsync(guest, "Platinum", 9, Ct);
        var never = Guid.CreateVersion7();
        await MemberAsync("Silver", guestId: never);

        (await QuoteAsync(TestTokens.Service(), guest)).Rates.ShouldBe([100m, 100m]);
        await using var db = fixture.CreateAppContext();
        var row = await db.MemberTiers.SingleAsync(m => m.GuestId == guest, Ct);
        row.Tier.ShouldBeNull();
        row.Erased.ShouldBeTrue();
    }

    [Fact]
    public async Task An_erasure_before_any_tier_leaves_a_tombstone()
    {
        var guest = Guid.CreateVersion7();

        await fixture.PublishGuestErasedAsync(guest, Ct);
        await WaitForAsync(guest, m => m.Erased);
        await fixture.PublishTierChangedAsync(guest, "Gold", 1, Ct);
        await MemberAsync("Silver", guestId: Guid.CreateVersion7());

        (await QuoteAsync(TestTokens.Service(), guest)).Rates.ShouldBe([100m, 100m]);
    }

    [Fact]
    public async Task A_member_without_a_tier_and_an_unknown_guest_pay_the_public_price()
    {
        var member = await MemberAsync(null);

        (await QuoteAsync(TestTokens.Service(), member)).Rates.ShouldBe([100m, 100m]);
        (await QuoteAsync(TestTokens.Service(), Guid.CreateVersion7())).Rates.ShouldBe([100m, 100m]);
    }

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("{0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3}")]
    public async Task A_malformed_guest_id_is_a_400(string guestId)
    {
        using var client = _api.CreateClient();

        using var response = await client.GetAsync(QuoteApiTests.Quote($"{Stay}&guestId={Uri.EscapeDataString(guestId)}"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("errorCodes").GetProperty("guestId")[0].GetString().ShouldBe("invalid_format");
    }

    /// <summary>Publishes a tier change and waits until the projection has it (version 1 unless given).</summary>
    private async Task<Guid> MemberAsync(string? tier, int version = 1, Guid? guestId = null)
    {
        var guest = guestId ?? Guid.CreateVersion7();
        await fixture.PublishTierChangedAsync(guest, tier, version, Ct);
        await WaitForAsync(guest, m => m.StreamVersion == version);
        return guest;
    }

    private async Task WaitForAsync(Guid guestId, Func<Pricing.Api.Domain.MemberTier, bool> done)
    {
        for (var i = 0; i < 100; i++)
        {
            await using var db = fixture.CreateAppContext();
            if (await db.MemberTiers.AsNoTracking().SingleOrDefaultAsync(m => m.GuestId == guestId, Ct) is { } row && done(row))
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        throw new ShouldAssertException($"the tier projection of {guestId} did not reach the expected state");
    }

    private async Task<(decimal[] Rates, string[] Rules)> QuoteAsync(string? token, Guid guestId)
    {
        using var client = _api.CreateClient();
        if (token is not null)
        {
            client.Authorize(token);
        }

        using var response = await client.GetAsync(QuoteApiTests.Quote($"{Stay}&guestId={guestId}"), Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var quote = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var nights = quote.GetProperty("nights").EnumerateArray().ToList();
        return (
            nights.Select(n => n.GetProperty("rate").GetDecimal()).ToArray(),
            nights.SelectMany(n => n.GetProperty("appliedRules").EnumerateArray().Select(r => r.GetString()!)).ToArray());
    }
}
