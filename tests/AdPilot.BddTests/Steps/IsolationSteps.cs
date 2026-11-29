using System.Net;
using System.Net.Http.Json;
using AdPilot.Application.Dtos;
using AdPilot.BddTests.Setup;
using AdPilot.IntegrationTests.Fixtures;
using Reqnroll;

namespace AdPilot.BddTests.Steps;

[Binding]
public sealed class IsolationSteps
{
    private HttpClient? _client;
    private HttpResponseMessage? _response;
    private Guid? _campaignId;
    private Guid? _advertiserId;

    [BeforeScenario]
    public void Reset()
    {
        _client = null;
        _response = null;
        _campaignId = null;
        _advertiserId = null;
    }

    [Given("a manager from agency A")]
    public async Task AManagerFromAgencyA()
    {
        _client = await BddSetup.Fixture.SignInAsync(ApiFixture.ManagerA);
    }

    [Given("a campaign owned by agency B")]
    public void ACampaignOwnedByAgencyB()
    {
        _campaignId = ApiFixture.CampaignB;
    }

    [When("the manager requests that campaign")]
    public async Task TheManagerRequestsThatCampaign()
    {
        Assert.NotNull(_client);
        Assert.NotNull(_campaignId);
        _response = await _client.GetAsync($"/api/v1/campaigns/{_campaignId}");
    }

    [Then("the response status is 404")]
    public void TheResponseStatusIs404()
    {
        Assert.NotNull(_response);
        Assert.Equal(HttpStatusCode.NotFound, _response.StatusCode);
    }

    [Given("an advertiser viewer")]
    public async Task AnAdvertiserViewer()
    {
        _client = await BddSetup.Fixture.SignInAsync(ApiFixture.ViewerA);
        var me = await _client.GetAsync("/api/v1/auth/me");
        var user = await me.Content.ReadFromJsonAsync<UserDto>(ApiFixture.Json);
        Assert.NotNull(user);
        _advertiserId = user.AdvertiserId;
    }

    [When("the viewer submits a valid campaign")]
    public async Task TheViewerSubmitsAValidCampaign()
    {
        Assert.NotNull(_client);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var body = new
        {
            name = $"Viewer attempt {Guid.NewGuid():N}",
            advertiserId = _advertiserId!.ToString(),
            channel = "Search",
            startDate = today.ToString("yyyy-MM-dd"),
            endDate = today.AddDays(7).ToString("yyyy-MM-dd"),
            budget = 1000m,
        };
        _response = await _client.PostAsJsonAsync("/api/v1/campaigns", body);
    }

    [Then("the response status is 403")]
    public void TheResponseStatusIs403()
    {
        Assert.NotNull(_response);
        Assert.Equal(HttpStatusCode.Forbidden, _response.StatusCode);
    }
}
