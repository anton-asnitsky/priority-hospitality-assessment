using Booking.Api.Auth;

namespace Booking.UnitTests.Infrastructure;

/// <summary>F-72 (T-19): the <c>hotel_ids</c> claim fails closed; any bad element means no hotel at all.</summary>
public sealed class HotelIdsClaimTests
{
    [Theory]
    [InlineData(new[] { "1" }, new[] { 1 })]
    [InlineData(new[] { "2", "1" }, new[] { 2, 1 })]
    [InlineData(new[] { "1", "1" }, new[] { 1 })]
    [InlineData(new[] { "1", "x" }, new int[0])]
    [InlineData(new[] { "0" }, new int[0])]
    [InlineData(new[] { "-1" }, new int[0])]
    [InlineData(new[] { "+1" }, new int[0])]
    [InlineData(new[] { " 1" }, new int[0])]
    [InlineData(new[] { "1.0" }, new int[0])]
    [InlineData(new[] { "99999999999" }, new int[0])]
    [InlineData(new[] { "" }, new int[0])]
    [InlineData(new string[0], new int[0])]
    public void Malformed_values_grant_no_hotel(string[] values, int[] expected) =>
        AuthClaims.ParseHotelIds(values).ShouldBe(expected);

    [Fact]
    public void More_than_the_cap_grants_no_hotel()
    {
        var atCap = Enumerable.Range(1, AuthClaims.MaxHotelIds).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();

        AuthClaims.ParseHotelIds(atCap).Count.ShouldBe(AuthClaims.MaxHotelIds);
        AuthClaims.ParseHotelIds([.. atCap, "51"]).ShouldBeEmpty();
    }
}
