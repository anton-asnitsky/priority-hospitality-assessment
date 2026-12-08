using Pricing.Api.Domain;

namespace Pricing.UnitTests;

/// <summary>ADR 0008 rules: $100 base (A-02), opt-in season and occupancy percentages, summed, rounded per night.</summary>
public class QuoteCalculatorTests
{
    private static readonly DateOnly June29 = new(2027, 6, 29);

    [Fact]
    public void Without_enabled_rules_every_night_is_the_base_rate()
    {
        var options = Options(summerEnabled: false, occupancyEnabled: false);

        var quote = QuoteCalculator.Calculate(1, "Deluxe", June29, June29.AddDays(4), options, _ => new Occupancy(4, 4));

        quote.Nights.Select(n => n.Rate).ShouldBe([100m, 100m, 100m, 100m]);
        quote.Nights.ShouldAllBe(n => n.AppliedRules.Count == 0);
        quote.Total.ShouldBe(400m);
        quote.Currency.ShouldBe("USD");
        quote.Nights.Select(n => n.Date).ShouldBe([June29, June29.AddDays(1), June29.AddDays(2), June29.AddDays(3)]);
    }

    [Fact]
    public void A_season_applies_only_to_the_nights_it_covers()
    {
        var quote = QuoteCalculator.Calculate(1, "Deluxe", June29, June29.AddDays(4), Options(summerEnabled: true), _ => default);

        quote.Nights.Select(n => n.Rate).ShouldBe([100m, 100m, 125m, 125m]);
        quote.Nights[2].AppliedRules.ShouldBe(["season:summer"]);
        quote.Total.ShouldBe(450m);
    }

    [Theory]
    [InlineData(3, 4, false)] // 75 %
    [InlineData(4, 5, false)] // exactly 80 %: "above" means strictly greater
    [InlineData(5, 6, true)]  // 83 %
    [InlineData(4, 4, true)]  // 100 %
    [InlineData(1, 0, false)] // inventory unknown: the rule cannot apply
    public void Occupancy_surcharge_applies_strictly_above_the_threshold(int booked, int sellable, bool applies)
    {
        var quote = QuoteCalculator.Calculate(1, "Suite", June29, June29.AddDays(1), Options(occupancyEnabled: true), _ => new Occupancy(booked, sellable));

        quote.Nights.Single().Rate.ShouldBe(applies ? 120m : 100m);
        quote.Nights.Single().AppliedRules.ShouldBe(applies ? ["occupancy"] : []);
    }

    [Fact]
    public void Rules_add_up_instead_of_compounding()
    {
        var july1 = new DateOnly(2027, 7, 1);

        var quote = QuoteCalculator.Calculate(1, "Suite", july1, july1.AddDays(1), Options(summerEnabled: true, occupancyEnabled: true), _ => new Occupancy(4, 4));

        quote.Nights.Single().Rate.ShouldBe(145m); // 100 * (1 + 25 % + 20 %), not 100 * 1.25 * 1.2 = 150
        quote.Nights.Single().AppliedRules.ShouldBe(["season:summer", "occupancy"]);
    }

    [Fact]
    public void Rates_are_rounded_to_cents_per_night_and_the_total_adds_them_up()
    {
        var options = Options();
        options.BaseRate = 99.99m;
        options.Seasons.Add(new SeasonRule { Name = "odd", Enabled = true, Start = "01-01", End = "12-31", Percent = 12.5m });

        var quote = QuoteCalculator.Calculate(1, "Standard", June29, June29.AddDays(3), options, _ => default);

        quote.Nights.ShouldAllBe(n => n.Rate == 112.49m); // 112.48875 -> 112.49
        quote.Total.ShouldBe(337.47m);
    }

    [Fact]
    public void Stacked_discounts_never_go_below_ten_percent_of_the_base_rate()
    {
        var options = Options();
        options.Seasons.Add(new SeasonRule { Name = "a", Enabled = true, Start = "01-01", End = "12-31", Percent = -90m });
        options.Seasons.Add(new SeasonRule { Name = "b", Enabled = true, Start = "01-01", End = "12-31", Percent = -50m });

        QuoteCalculator.Calculate(1, "Standard", June29, June29.AddDays(1), options, _ => default).Total.ShouldBe(10m);
    }

    [Theory]
    [InlineData("12-20", "01-05", "2027-12-19", false)]
    [InlineData("12-20", "01-05", "2027-12-20", true)]
    [InlineData("12-20", "01-05", "2028-01-05", true)]
    [InlineData("12-20", "01-05", "2028-01-06", false)]
    [InlineData("07-01", "08-31", "2027-08-31", true)]
    [InlineData("07-01", "08-31", "2027-09-01", false)]
    [InlineData("02-29", "02-29", "2028-02-29", true)]
    public void Seasons_are_inclusive_and_may_wrap_the_new_year(string start, string end, string night, bool covered)
    {
        new SeasonRule { Start = start, End = end }.Covers(DateOnly.Parse(night, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(covered);
    }

    [Theory]
    [InlineData("7-1")]
    [InlineData("13-01")]
    [InlineData("02-30")]
    [InlineData("00-10")]
    [InlineData("07/01")]
    [InlineData("")]
    public void Malformed_season_dates_are_rejected(string value)
    {
        SeasonRule.TryParseMonthDay(value, out _).ShouldBeFalse();
        var options = Options();
        options.Seasons.Add(new SeasonRule { Name = "bad", Start = value, End = "08-31" });
        options.Validate().ShouldNotBeEmpty();
    }

    [Theory]
    [InlineData("Silver", 98)]
    [InlineData("Gold", 95)]
    [InlineData("Platinum", 90)]
    public void A_members_tier_discount_applies_to_every_night(string tier, decimal rate)
    {
        var options = Options();
        options.Loyalty.Enabled = true;

        var quote = QuoteCalculator.Calculate(1, "Deluxe", June29, June29.AddDays(2), options, _ => default, tier);

        quote.Nights.Select(n => n.Rate).ShouldBe([rate, rate]);
        quote.Nights.ShouldAllBe(n => n.AppliedRules.SequenceEqual(new[] { $"loyalty:{tier}" }));
        quote.Total.ShouldBe(rate * 2);
    }

    [Fact]
    public void The_tier_discount_adds_to_the_other_rules()
    {
        var options = Options(summerEnabled: true);
        options.Loyalty.Enabled = true;

        var quote = QuoteCalculator.Calculate(1, "Deluxe", new(2027, 7, 1), new(2027, 7, 2), options, _ => default, "Gold");

        // +25 % summer and -5 % Gold = +20 %, never 125 * 0.95.
        quote.Nights.Single().Rate.ShouldBe(120m);
        quote.Nights.Single().AppliedRules.ShouldBe(["season:summer", "loyalty:Gold"]);
    }

    [Theory]
    [InlineData(false, "Gold")]
    [InlineData(true, null)]
    [InlineData(true, "Diamond")]
    [InlineData(true, "gold")]
    public void Without_the_rule_or_a_known_tier_the_member_pays_the_public_price(bool enabled, string? tier)
    {
        var options = Options();
        options.Loyalty.Enabled = enabled;

        var quote = QuoteCalculator.Calculate(1, "Deluxe", June29, June29.AddDays(1), options, _ => default, tier);

        quote.Nights.Single().Rate.ShouldBe(100m);
        quote.Nights.Single().AppliedRules.ShouldBeEmpty();
    }

    [Fact]
    public void Tier_percentages_must_be_known_tiers_and_discounts()
    {
        new PricingOptions().Loyalty.Tiers.ShouldBe(new Dictionary<string, decimal> { ["Silver"] = -2, ["Gold"] = -5, ["Platinum"] = -10 }, ignoreOrder: true);
        var unknown = new PricingOptions();
        unknown.Loyalty.Tiers["Diamond"] = -20;
        unknown.Validate().ShouldNotBeEmpty();
        var surcharge = new PricingOptions();
        surcharge.Loyalty.Tiers["Gold"] = 5;
        surcharge.Validate().ShouldNotBeEmpty();
        var tooDeep = new PricingOptions();
        tooDeep.Loyalty.Tiers["Platinum"] = -91;
        tooDeep.Validate().ShouldNotBeEmpty();
    }

    [Fact]
    public void The_default_rate_card_is_valid_and_out_of_range_values_are_not()
    {
        new PricingOptions().Validate().ShouldBeEmpty();
        new PricingOptions { BaseRate = 0 }.Validate().ShouldNotBeEmpty();
        new PricingOptions { Currency = "usd" }.Validate().ShouldNotBeEmpty();
        new PricingOptions { MaxNights = 0 }.Validate().ShouldNotBeEmpty();
        new PricingOptions { Occupancy = new OccupancyRule { ThresholdPercent = 100 } }.Validate().ShouldNotBeEmpty();
        new PricingOptions { Occupancy = new OccupancyRule { Percent = 301 } }.Validate().ShouldNotBeEmpty();
    }

    private static PricingOptions Options(bool summerEnabled = false, bool occupancyEnabled = false)
    {
        var options = new PricingOptions { Occupancy = new OccupancyRule { Enabled = occupancyEnabled } };
        options.Seasons.Add(new SeasonRule { Name = "summer", Enabled = summerEnabled, Start = "07-01", End = "08-31", Percent = 25 });
        return options;
    }
}
