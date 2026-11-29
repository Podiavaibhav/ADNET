using System.Net;
using System.Net.Http.Json;
using AdPilot.Application.Dtos;
using AdPilot.BddTests.Setup;
using AdPilot.Domain;
using AdPilot.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Reqnroll;

namespace AdPilot.BddTests.Steps;

[Binding]
public sealed class SpendSteps
{
    private HttpClient? _client;
    private Guid? _campaignId;
    private HttpResponseMessage? _response;

    [BeforeScenario]
    public void Reset()
    {
        _client = null;
        _campaignId = null;
        _response = null;
    }

    [Given("an active campaign with a budget of 1000")]
    public async Task AnActiveCampaignWithABudgetOf1000()
    {
        _client = await BddSetup.Fixture.SignInAsync(ApiFixture.ManagerA);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var create = await _client.PostAsJsonAsync("/api/v1/campaigns",
            new CampaignRequest($"BDD spend probe {Guid.NewGuid():N}", ApiFixture.AdvertiserA, "Search",
                today, today.AddDays(30), 1000m, null));
        create.EnsureSuccessStatusCode();
        var draft = (await create.Content.ReadFromJsonAsync<CampaignDto>(ApiFixture.Json))!;

        var activate = await _client.PostAsJsonAsync($"/api/v1/campaigns/{draft.Id}/status",
            new { status = "Active", rowVersion = draft.RowVersion });
        activate.EnsureSuccessStatusCode();
        var campaign = (await activate.Content.ReadFromJsonAsync<CampaignDto>(ApiFixture.Json))!;
        _campaignId = campaign.Id;
    }

    [When("spend of 100 is sent twice with the same key")]
    public async Task SpendOf100IsSentTwiceWithTheSameKey()
    {
        Assert.NotNull(_client);
        Assert.NotNull(_campaignId);

        var key = $"bdd-retry-{Guid.NewGuid():N}";
        const decimal amount = 100m;

        var firstReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/campaigns/{_campaignId}/spend")
        {
            Content = JsonContent.Create(new RecordSpendRequest(amount)),
        };
        firstReq.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        _response = await _client.SendAsync(firstReq);
        Assert.Equal(HttpStatusCode.Created, _response.StatusCode);

        var secondReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/campaigns/{_campaignId}/spend")
        {
            Content = JsonContent.Create(new RecordSpendRequest(amount)),
        };
        secondReq.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        _response = await _client.SendAsync(secondReq);
        Assert.Equal(HttpStatusCode.OK, _response.StatusCode);
    }

    [Then("the campaign spend is 100")]
    public async Task TheCampaignSpendIs100()
    {
        Assert.NotNull(_campaignId);
        var campaignId = _campaignId.Value;
        await using var db = BddSetup.Fixture.CreateDbContext(ApiFixture.TenantA);
        var campaign = await db.Set<Campaign>().FirstOrDefaultAsync(c => c.Id == campaignId);
        Assert.NotNull(campaign);
        Assert.Equal(100m, campaign.Spent);
    }
}
