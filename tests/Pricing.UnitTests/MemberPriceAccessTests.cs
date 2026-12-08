using System.Security.Claims;
using Pricing.Api.Infrastructure.Auth;

namespace Pricing.UnitTests;

/// <summary>
/// F-71 (services.md 6.2): only booking-api's own token (audience <c>pricing-api</c>, scope <c>prices.member</c>) may ask
/// for a guest's member price. Everyone else gets the public price, so the anonymous route never reveals a tier.
/// </summary>
public class MemberPriceAccessTests
{
    private static readonly Guid GuestId = Guid.Parse("0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3");

    [Fact]
    public void Booking_apis_token_may_price_for_any_guest()
    {
        PricingAuth.MayPriceFor(Service("prices.member"), GuestId).ShouldBeTrue();
        PricingAuth.MayPriceFor(Service("rooms.read prices.member"), Guid.CreateVersion7()).ShouldBeTrue();
    }

    [Theory]
    [InlineData("rooms.read")]
    [InlineData("prices.member.extra")]
    [InlineData("")]
    public void A_token_without_the_scope_may_not(string scope) =>
        PricingAuth.MayPriceFor(Service(scope), GuestId).ShouldBeFalse();

    [Fact]
    public void A_token_without_exactly_one_client_id_may_not()
    {
        PricingAuth.MayPriceFor(Principal(("aud", "pricing-api"), ("sub", "client:booking-api"), ("scope", "prices.member")), GuestId).ShouldBeFalse();
        PricingAuth.MayPriceFor(
            Principal(("aud", "pricing-api"), ("sub", "client:booking-api"), ("client_id", "booking-api"), ("client_id", "other"), ("scope", "prices.member")), GuestId)
            .ShouldBeFalse();
    }

    [Theory]
    [InlineData("analytics", "client:analytics")]
    [InlineData("booking-api", "client:analytics")]
    [InlineData("analytics", "client:booking-api")]
    public void Another_service_client_may_not(string clientId, string subject) =>
        PricingAuth.MayPriceFor(
            Principal(("aud", "pricing-api"), ("sub", subject), ("client_id", clientId), ("scope", "prices.member")), GuestId).ShouldBeFalse();

    [Theory]
    [InlineData("Guest")]
    [InlineData("Staff")]
    [InlineData("Admin")]
    public void User_tokens_get_the_public_price_even_for_their_own_guest(string role) =>
        PricingAuth.MayPriceFor(
            Principal(("aud", "priority-hospitality-api"), ("role", role), ("guest_id", GuestId.ToString()), ("client_id", "x"), ("scope", "prices.member")),
            GuestId).ShouldBeFalse();

    [Fact]
    public void A_token_for_two_audiences_may_not() =>
        PricingAuth.MayPriceFor(
            Principal(("aud", "pricing-api"), ("aud", "priority-hospitality-api"), ("client_id", "booking-api"), ("scope", "prices.member")),
            GuestId).ShouldBeFalse();

    [Fact]
    public void Anonymous_callers_and_the_empty_guest_get_the_public_price()
    {
        PricingAuth.MayPriceFor(new ClaimsPrincipal(new ClaimsIdentity()), GuestId).ShouldBeFalse();
        PricingAuth.MayPriceFor(Service("prices.member"), Guid.Empty).ShouldBeFalse();
    }

    private static ClaimsPrincipal Service(string scope) =>
        Principal(("aud", "pricing-api"), ("sub", "client:booking-api"), ("client_id", "booking-api"), ("scope", scope));

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), authenticationType: "Bearer"));
}
