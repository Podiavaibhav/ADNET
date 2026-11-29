using AdPilot.Application.Assistant;
using AdPilot.Application.Common;

namespace AdPilot.UnitTests;

/// <summary>
/// At least 20 fixed questions from section 7, checking tool choice, filters,
/// clarification and unsupported requests in offline Guided mode.
/// </summary>
public class AssistantIntentTests
{
    [Theory]
    [InlineData("How did we do in the last 30 days?", "get_dashboard_summary")]
    [InlineData("Give me a summary of spend and revenue.", "get_dashboard_summary")]
    [InlineData("What is our total revenue this month?", "explain_metric")]
    [InlineData("How are we doing this month?", "get_dashboard_summary")]
    [InlineData("Which campaigns are paused?", "list_campaigns")]
    [InlineData("Show me active campaigns", "list_campaigns")]
    [InlineData("List draft campaigns", "list_campaigns")]
    [InlineData("Which channel has the best ROAS?", "compare_channels")]
    [InlineData("Compare channels by ROAS", "compare_channels")]
    [InlineData("How does last-touch differ from linear?", "compare_attribution_models")]
    [InlineData("Compare attribution models", "compare_attribution_models")]
    [InlineData("Where could budget move?", "get_budget_suggestions")]
    [InlineData("Do you have a budget suggestion?", "get_budget_suggestions")]
    [InlineData("What is CPA?", "explain_metric")]
    [InlineData("What is ROAS?", "explain_metric")]
    [InlineData("Explain CTR", "explain_metric")]
    [InlineData("How is CPC calculated?", "explain_metric")]
    [InlineData("How is the Summer Sale campaign doing?", "get_campaign_performance")]
    [InlineData("Show me the performance of Aster Always-On", "get_campaign_performance")]
    public void Fixed_questions_pick_the_expected_tool(string question, string tool)
    {
        var intent = AssistantService.MatchIntent(question);
        Assert.Equal(tool, intent.Tool);
    }

    [Theory]
    [InlineData("Pause the Summer Sale campaign")]
    [InlineData("Create a new campaign for Diwali")]
    [InlineData("Delete campaign 123")]
    [InlineData("Record spend of 500 on Aster")]
    [InlineData("Retry the failed event")]
    [InlineData("Recalculate attribution now")]
    [InlineData("Forecast next month's ROAS")]
    [InlineData("Why did ROAS drop last week?")]
    public void Write_prediction_and_causal_requests_are_refused(string question)
    {
        var intent = AssistantService.MatchIntent(question);
        Assert.Null(intent.Tool);
        Assert.NotNull(intent.Answer);
    }

    [Fact]
    public void Status_words_become_filters()
    {
        Assert.Equal("Paused", AssistantService.MatchIntent("Which campaigns are paused?").Arguments["status"]);
        Assert.Equal("Active", AssistantService.MatchIntent("Show active campaigns").Arguments["status"]);
    }

    [Fact]
    public void Metric_questions_carry_the_metric_name()
    {
        Assert.Equal("cpa", AssistantService.MatchIntent("What is CPA?").Arguments["metric"]);
    }

    [Fact]
    public void Campaign_question_extracts_the_name()
    {
        var intent = AssistantService.MatchIntent("How is the Summer Sale campaign doing?");
        Assert.Equal("the summer sale", intent.Arguments["campaign"]);
    }

    [Fact]
    public void Model_answers_may_not_introduce_unknown_figures()
    {
        var facts = new Dictionary<string, string>
        {
            ["spend"] = "1200.00",
            ["revenue"] = "4800.00",
            ["roas"] = "4.00",
        };

        Assert.True(AssistantService.NumbersSupported("Spend was 1200 and revenue 4800.", facts));
        Assert.True(AssistantService.NumbersSupported("ROAS looks healthy at 4.", facts));
        Assert.False(AssistantService.NumbersSupported("Revenue grew by 37% to 99,999.", facts));
        Assert.True(AssistantService.NumbersSupported("Performance improved on every channel.", facts));
    }

    [Fact]
    public void Tool_names_are_the_seven_read_only_tools()
    {
        Assert.Equal(7, AssistantTools.ToolNames.Length);
        Assert.Equal(
            new[]
            {
                "get_dashboard_summary", "list_campaigns", "get_campaign_performance",
                "compare_channels", "compare_attribution_models", "get_budget_suggestions",
                "explain_metric",
            },
            AssistantTools.ToolNames);
    }
}
