using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdPilot.Application.Dtos;
using AdPilot.Domain;
using AdPilot.IntegrationTests.Fixtures;

namespace AdPilot.IntegrationTests;

[Collection(ApiCollection.Name)]
public class AuthAndCampaignTests(ApiFixture fixture)
{
    private static StringContent JsonBody(object value) =>
        new(JsonSerializer.Serialize(value), System.Text.Encoding.UTF8, "application/json");

    [Fact]
    public async Task Login_me_refresh_and_logout()
    {
        var client = fixture.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest { Email = ApiFixture.ManagerA, Password = ApiFixture.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var body = await login.Content.ReadFromJsonAsync<LoginResponse>(ApiFixture.Json);
        Assert.NotNull(body);
        Assert.Equal(Roles.CampaignManager, body!.User.Role);

        var setCookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth", setCookie, StringComparison.OrdinalIgnoreCase);

        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", body.AccessToken);
        var me = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var refreshed = await client.PostAsync("/api/v1/auth/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var rotated = await refreshed.Content.ReadFromJsonAsync<LoginResponse>(ApiFixture.Json);
        Assert.NotEqual(body.AccessToken, rotated!.AccessToken);

        var logout = await client.PostAsync("/api/v1/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var afterLogout = await client.PostAsync("/api/v1/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task A_refresh_token_can_only_be_used_once()
    {
        var client = fixture.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest { Email = ApiFixture.AdminA, Password = ApiFixture.Password });
        var original = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/auth/refresh", null)).StatusCode);

        // Replay the first token with a fresh client that has no cookie jar.
        var replay = fixture.Factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        request.Headers.Add("Cookie", original);
        var response = await replay.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_look_the_same()
    {
        var client = fixture.CreateClient();
        var wrong = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest { Email = ApiFixture.ManagerA, Password = "not-the-password" });
        var unknown = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest { Email = "nobody@alpha.test", Password = ApiFixture.Password });

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);

        // Same detail; only the per-request trace id differs.
        using var first = JsonDocument.Parse(await wrong.Content.ReadAsStringAsync());
        using var second = JsonDocument.Parse(await unknown.Content.ReadAsStringAsync());
        Assert.Equal(
            first.RootElement.GetProperty("detail").GetString(),
            second.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Deactivated_user_loses_access_immediately()
    {
        var email = $"temp-{Guid.NewGuid():N}@alpha.test";
        var admin = await fixture.SignInAsync(ApiFixture.AdminA);

        var created = await admin.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest(email, ApiFixture.Password, Roles.CampaignManager, null));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var user = await created.Content.ReadFromJsonAsync<UserDto>(ApiFixture.Json);

        var manager = await fixture.SignInAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/v1/campaigns")).StatusCode);

        var patch = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/users/{user!.Id}")
        {
            Content = JsonBody(new { isActive = false }),
        };
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(patch)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/v1/campaigns")).StatusCode);
    }

    [Fact]
    public async Task Viewers_are_read_only_and_scoped_to_one_advertiser()
    {
        var viewer = await fixture.SignInAsync(ApiFixture.ViewerA);

        var list = await viewer.GetAsync("/api/v1/campaigns");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await list.Content.ReadFromJsonAsync<PagedResponse<CampaignDto>>(ApiFixture.Json);
        Assert.All(page!.Items, campaign => Assert.Equal(ApiFixture.AdvertiserA, campaign.AdvertiserId));

        var create = await viewer.PostAsync("/api/v1/campaigns",
            JsonBody(new CampaignRequest(
                "Viewer attempt", ApiFixture.AdvertiserA, "Search",
                DateOnly.FromDateTime(DateTime.UtcNow), DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)), 1000m, null)));
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        var otherTenant = await viewer.GetAsync($"/api/v1/campaigns/{ApiFixture.CampaignB}");
        Assert.Equal(HttpStatusCode.NotFound, otherTenant.StatusCode);
    }

    [Fact]
    public async Task Campaign_lifecycle_and_read_only_rules_are_enforced()
    {
        var manager = await fixture.SignInAsync(ApiFixture.ManagerA);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var create = await manager.PostAsync("/api/v1/campaigns", JsonBody(new CampaignRequest(
            $"Lifecycle {Guid.NewGuid():N}", ApiFixture.AdvertiserA, "Display",
            today, today.AddDays(30), 50_000m, null)));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var campaign = await create.Content.ReadFromJsonAsync<CampaignDto>(ApiFixture.Json);
        Assert.Equal("Draft", campaign!.Status);

        var activate = await manager.PostAsync($"/api/v1/campaigns/{campaign.Id}/status",
            JsonBody(new { status = "Active", rowVersion = campaign.RowVersion }));
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
        var paused = await activate.Content.ReadFromJsonAsync<CampaignDto>(ApiFixture.Json);

        var invalid = await manager.PostAsync($"/api/v1/campaigns/{campaign.Id}/status",
            JsonBody(new { status = "Draft", rowVersion = paused!.RowVersion }));
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);

        var complete = await manager.PostAsync($"/api/v1/campaigns/{campaign.Id}/status",
            JsonBody(new { status = "Completed", rowVersion = paused.RowVersion }));
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var completed = await complete.Content.ReadFromJsonAsync<CampaignDto>(ApiFixture.Json);

        var edit = await manager.PutAsync($"/api/v1/campaigns/{campaign.Id}", JsonBody(new CampaignRequest(
            "Renamed after completion", ApiFixture.AdvertiserA, "Display",
            today, today.AddDays(30), 60_000m, completed!.RowVersion)));
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);

        var delete = await manager.DeleteAsync($"/api/v1/campaigns/{campaign.Id}");
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
    }

    [Fact]
    public async Task Cross_tenant_campaign_access_is_not_found()
    {
        var adminB = await fixture.SignInAsync(ApiFixture.AdminB);
        var response = await adminB.GetAsync($"/api/v1/campaigns/{ApiFixture.CampaignA}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Errors_are_correlation_tagged_problem_details()
    {
        var manager = await fixture.SignInAsync(ApiFixture.ManagerA);
        var response = await manager.GetAsync($"/api/v1/campaigns/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("detail", body);
        Assert.True(body.Contains("traceId") || response.Headers.Contains("X-Correlation-Id"));

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var traceId = problem.RootElement.GetProperty("traceId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(traceId));
        Assert.True(response.Headers.Contains("X-Correlation-Id"));
    }
}

/// <summary>Mirror of the API paged envelope for deserialisation in tests.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
