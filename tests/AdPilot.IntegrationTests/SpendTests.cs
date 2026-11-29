using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using AdPilot.Application.Common;
using AdPilot.Application.Dtos;
using AdPilot.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Text.Json;
using Xunit;
using Xunit;

namespace AdPilot.IntegrationTests;

[Collection(ApiCollection.Name)]
public class SpendTests(ApiFixture fixture)
{
    record TestClient(HttpClient Client, Guid ManagerId);

    private static async Task<TestClient> SignInManagerAsync(ApiFixture fixture)
    {
        var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        var response = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest { Email = ApiFixture.ManagerA, Password = ApiFixture.Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<LoginResponse>(ApiFixture.Json);
        Assert.NotNull(body);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", body!.AccessToken);
        return new TestClient(client, body!.User.Id);
    }

    private static async Task<CampaignDto> CreateCampaignAsync(TestClient mgr, decimal budget)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var response = await mgr.Client.PostAsJsonAsync("/api/v1/campaigns", new CampaignRequest(
            $"Spend probe {Guid.NewGuid():N}", ApiFixture.AdvertiserA, "Search",
            today, today.AddDays(30), budget, null));
        response.EnsureSuccessStatusCode();
        var draft = (await response.Content.ReadFromJsonAsync<CampaignDto>(ApiFixture.Json))!;

        var activate = await mgr.Client.PostAsJsonAsync($"/api/v1/campaigns/{draft.Id}/status",
            new { status = "Active", rowVersion = draft.RowVersion });
        activate.EnsureSuccessStatusCode();
        return (await activate.Content.ReadFromJsonAsync<CampaignDto>(ApiFixture.Json))!;
    }

    private static Task<HttpResponseMessage> SpendAsync(
        TestClient mgr, Guid campaignId, decimal amount, string idempotencyKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/campaigns/{campaignId}/spend")
        {
            Content = JsonContent.Create(new RecordSpendRequest(amount)),
        };
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        return mgr.Client.SendAsync(request);
    }

    [Fact]
    public async Task Two_hundred_rupees_of_tens_on_a_thousand_budget_gives_exactly_one_hundred_entries()
    {
        var mgr = await SignInManagerAsync(fixture);
        var campaign = await CreateCampaignAsync(mgr, 1000m);

        var tasks = Enumerable.Range(0, 200).Select(i =>
            SpendAsync(mgr, campaign.Id, 10m, $"bulk-{i}")).ToList();
        var responses = (await Task.WhenAll(tasks)).ToList();

        var created = responses.Count(r => r.StatusCode == HttpStatusCode.Created);
        var conflicts = responses.Count(r => (int)r.StatusCode == 409);
        var failed = responses.Where(r =>
            (int)r.StatusCode != (int)HttpStatusCode.Created &&
            (int)r.StatusCode != (int)HttpStatusCode.Conflict &&
            (int)r.StatusCode != 409)
            .Select(r => (int)r.StatusCode)
            .ToList();

        Assert.Empty(failed);
        Assert.Equal(100, created);
        Assert.Equal(100, conflicts);

        await using var db = fixture.CreateDbContext(ApiFixture.TenantA);
        Assert.Equal(1000m, db.Campaigns.Single(c => c.Id == campaign.Id).Spent);
        Assert.Equal(100, db.SpendEntries.Count(s => s.CampaignId == campaign.Id));
        Assert.Equal(1000m, db.SpendEntries.Where(s => s.CampaignId == campaign.Id).Sum(s => s.Amount));
    }

    [Fact]
    public async Task Fifty_requests_with_one_key_record_one_entry_and_replay_it()
    {
        var mgr = await SignInManagerAsync(fixture);
        var campaign = await CreateCampaignAsync(mgr, 5000m);
        const string key = "one-key-50-times";

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ =>
            SpendAsync(mgr, campaign.Id, 20m, key)));

        Assert.All(responses, response =>
            Assert.True(
                response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
                $"unexpected {(int)response.StatusCode}"));

        await using var db = fixture.CreateDbContext(ApiFixture.TenantA);
        Assert.Equal(1, db.SpendEntries.Count(s => s.CampaignId == campaign.Id));
        Assert.Equal(20m, db.Campaigns.Single(c => c.Id == campaign.Id).Spent);
    }

    [Fact]
    public async Task Reusing_a_key_with_a_different_amount_returns_422_problem_details()
    {
        var mgr = await SignInManagerAsync(fixture);
        var campaign = await CreateCampaignAsync(mgr, 5000m);
        const string key = "same-key-different-body";

        var firstResponse = await SpendAsync(mgr, campaign.Id, 20m, key);
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        var firstJson = await firstResponse.Content.ReadFromJsonAsync<RecordSpendResponse>(ApiFixture.Json);
        Assert.NotNull(firstJson);
        Assert.Equal(20m, firstJson.Amount);
        Assert.False(firstJson.Replayed);

        // Different amount with same key: 422 Problem Details per SPEC.md.
        var secondResponse = await SpendAsync(mgr, campaign.Id, 25m, key);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, secondResponse.StatusCode);
        Assert.Equal("application/problem+json", secondResponse.Content.Headers.ContentType?.MediaType);

        var secondRaw = await secondResponse.Content.ReadAsStringAsync();
        Assert.Contains("traceId", secondRaw);
        Assert.Contains("idempotencyKey", secondRaw);

        using var problem = JsonDocument.Parse(secondRaw);
        Assert.Equal(422, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Unprocessable request", problem.RootElement.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.RootElement.GetProperty("traceId").GetString()));

        // Ledger must not change: still one entry, Spent still 20.
        await using var db = fixture.CreateDbContext(ApiFixture.TenantA);
        Assert.Equal(1, db.SpendEntries.Count(s => s.CampaignId == campaign.Id));
        Assert.Equal(20m, db.Campaigns.Single(c => c.Id == campaign.Id).Spent);
    }

    [Fact]
    public async Task Spend_needs_an_idempotency_key_and_a_positive_amount()
    {
        var mgr = await SignInManagerAsync(fixture);
        var campaign = await CreateCampaignAsync(mgr, 5000m);

        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/campaigns/{campaign.Id}/spend")
        {
            Content = JsonContent.Create(new RecordSpendRequest(10m)),
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await mgr.Client.SendAsync(request)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await SpendAsync(mgr, campaign.Id, 0m, "zero")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SpendAsync(mgr, campaign.Id, 10.001m, "three-decimals")).StatusCode);
    }
}
