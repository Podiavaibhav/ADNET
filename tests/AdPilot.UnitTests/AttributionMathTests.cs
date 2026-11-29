using AdPilot.Domain;

namespace AdPilot.UnitTests;

public class AttributionMathTests
{
    private static AdEvent Click(string userRef, DateTime at, Guid? campaignId = null) => new()
    {
        TenantId = Guid.NewGuid(),
        EventId = Guid.NewGuid(),
        Type = AdEventType.Click,
        AdvertiserId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        CampaignId = campaignId ?? Guid.Parse("22222222-2222-2222-2222-222222222222"),
        UserRef = userRef,
        OccurredAt = at,
        ReceivedAt = at,
        PayloadHash = "x",
    };

    [Fact]
    public void No_touch_is_rejected_so_credit_is_never_invented()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AttributionMath.Allocate(AttributionModel.Linear, 10000, 0));
    }

    [Fact]
    public void One_click_takes_all_credit_in_every_model()
    {
        foreach (var model in Enum.GetValues<AttributionModel>())
        {
            var split = Assert.Single(AttributionMath.Allocate(model, 10000, 1));
            Assert.Equal(100m, split.Revenue);
            Assert.Equal(1m, split.Fraction);
        }
    }

    [Fact]
    public void Hundred_rupees_across_three_clicks_is_33_33_33_33_33_34()
    {
        var splits = AttributionMath.Allocate(AttributionModel.Linear, 10000, 3);
        Assert.Equal(new[] { 33.33m, 33.33m, 33.34m }, splits.Select(s => s.Revenue));
        Assert.Equal(100m, splits.Sum(s => s.Revenue));
    }

    [Fact]
    public void Linear_fractions_have_six_decimals_and_sum_to_one()
    {
        var splits = AttributionMath.Allocate(AttributionModel.Linear, 10000, 3);
        Assert.Equal(0.333333m, splits[0].Fraction);
        Assert.Equal(0.333333m, splits[1].Fraction);
        Assert.Equal(0.333334m, splits[2].Fraction);
        Assert.Equal(1m, splits.Sum(s => s.Fraction));
    }

    [Fact]
    public void First_and_last_touch_pick_the_right_ends()
    {
        var first = AttributionMath.Allocate(AttributionModel.FirstTouch, 5000, 3);
        Assert.Equal(new[] { 50m, 0m, 0m }, first.Select(s => s.Revenue));
        var last = AttributionMath.Allocate(AttributionModel.LastTouch, 5000, 3);
        Assert.Equal(new[] { 0m, 0m, 50m }, last.Select(s => s.Revenue));
    }

    [Fact]
    public void Thirty_day_boundary_is_included_and_conversion_time_is_excluded()
    {
        var conversionAt = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        var boundary = conversionAt.AddDays(-30);
        var impression = Click("u1", conversionAt.AddHours(-2));
        impression.Type = AdEventType.Impression;
        var events = new[]
        {
            Click("u1", boundary.AddSeconds(-1)),
            Click("u1", boundary),
            Click("u1", conversionAt),
            Click("u1", conversionAt.AddHours(-1)),
            Click("u2", conversionAt.AddHours(-1)),
            impression,
        };

        var eligible = AttributionMath.EligibleTouches(
            events, events[0].AdvertiserId, "u1", conversionAt).ToList();

        Assert.Equal(2, eligible.Count);
        Assert.Equal(boundary, eligible[0].OccurredAt);
        Assert.Equal(conversionAt.AddHours(-1), eligible[1].OccurredAt);
    }

    [Fact]
    public void Equal_timestamps_are_ordered_by_event_id()
    {
        var at = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        var first = Click("u1", at);
        var second = Click("u1", at);
        // Ensure a known ordering by rebuilding with fixed ids.
        first.EventId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        second.EventId = Guid.Parse("00000000-0000-0000-0000-000000000002");

        var eligible = AttributionMath.EligibleTouches(
            [second, first], first.AdvertiserId, "u1", at.AddMinutes(1)).ToList();

        Assert.Equal(new[] { first.EventId, second.EventId }, eligible.Select(e => e.EventId));
    }

    [Fact]
    public void Repeat_clicks_on_one_campaign_are_separate_touches()
    {
        var at = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
        var campaign = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var events = new[]
        {
            Click("u1", at.AddHours(-3), campaign),
            Click("u1", at.AddHours(-2), campaign),
            Click("u1", at.AddHours(-1), campaign),
        };

        var eligible = AttributionMath.EligibleTouches(events, events[0].AdvertiserId, "u1", at).ToList();
        var splits = AttributionMath.Allocate(AttributionModel.Linear, 10000, eligible.Count);
        Assert.Equal(3, splits.Count);
        Assert.Equal(100m, splits.Sum(s => s.Revenue));
    }
}
