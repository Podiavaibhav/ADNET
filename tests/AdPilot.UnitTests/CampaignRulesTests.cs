using AdPilot.Domain;

namespace AdPilot.UnitTests;

public class CampaignRulesTests
{
    [Theory]
    [InlineData(CampaignStatus.Draft, CampaignStatus.Active, true)]
    [InlineData(CampaignStatus.Active, CampaignStatus.Paused, true)]
    [InlineData(CampaignStatus.Active, CampaignStatus.Completed, true)]
    [InlineData(CampaignStatus.Paused, CampaignStatus.Active, true)]
    [InlineData(CampaignStatus.Paused, CampaignStatus.Completed, true)]
    [InlineData(CampaignStatus.Completed, CampaignStatus.Active, false)]
    [InlineData(CampaignStatus.Draft, CampaignStatus.Completed, false)]
    [InlineData(CampaignStatus.Draft, CampaignStatus.Paused, false)]
    [InlineData(CampaignStatus.Active, CampaignStatus.Draft, false)]
    public void Lifecycle_only_allows_the_documented_moves(
        CampaignStatus from, CampaignStatus to, bool allowed)
    {
        Assert.Equal(allowed, CampaignRules.CanTransition(from, to));
    }

    [Fact]
    public void Completed_campaigns_are_read_only()
    {
        Assert.False(CampaignRules.IsEditable(CampaignStatus.Completed));
        Assert.True(CampaignRules.IsEditable(CampaignStatus.Active));
    }

    [Fact]
    public void Only_drafts_with_no_events_or_spend_can_be_deleted()
    {
        Assert.True(CampaignRules.CanDelete(CampaignStatus.Draft, hasEventsOrSpend: false));
        Assert.False(CampaignRules.CanDelete(CampaignStatus.Draft, hasEventsOrSpend: true));
        Assert.False(CampaignRules.CanDelete(CampaignStatus.Active, hasEventsOrSpend: false));
        Assert.False(CampaignRules.CanDelete(CampaignStatus.Completed, hasEventsOrSpend: false));
    }

    [Fact]
    public void End_date_cannot_precede_start_date()
    {
        var start = new DateOnly(2026, 11, 28);
        Assert.NotNull(CampaignRules.ValidateDates(start, start.AddDays(-1)));
        Assert.Null(CampaignRules.ValidateDates(start, start));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-1, 0, false)]
    [InlineData(100, 100, true)]
    [InlineData(99, 100, false)]
    public void Budget_is_positive_and_never_below_spend(decimal budget, decimal spent, bool valid)
    {
        Assert.Equal(valid, CampaignRules.ValidateBudget(budget, spent) is null);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("Search always-on", true)]
    public void Name_length_is_enforced(string name, bool valid)
    {
        Assert.Equal(valid, CampaignRules.ValidateName(name) is null);
    }

    [Fact]
    public void Name_over_120_characters_is_rejected()
    {
        Assert.NotNull(CampaignRules.ValidateName(new string('a', 121)));
        Assert.Null(CampaignRules.ValidateName(new string('a', 120)));
    }

    [Theory]
    [InlineData("0.001", false)]
    [InlineData("12.345", false)]
    [InlineData("12.34", true)]
    public void Spend_allows_at_most_two_decimals(string amount, bool valid)
    {
        Assert.Equal(valid, CampaignRules.ValidateSpend(decimal.Parse(amount)) is null);
    }
}
