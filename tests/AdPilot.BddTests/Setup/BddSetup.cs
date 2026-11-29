using AdPilot.IntegrationTests.Fixtures;
using Reqnroll;

namespace AdPilot.BddTests.Setup;

[Binding]
public class BddSetup
{
    public static ApiFixture Fixture { get; private set; } = null!;

    [BeforeTestRun]
    public static void Initialize()
    {
        Fixture = new ApiFixture();
        Fixture.InitializeAsync().GetAwaiter().GetResult();
    }

    [AfterTestRun]
    public static async Task DisposeAsync()
    {
        if (Fixture is not null)
        {
            await Fixture.DisposeAsync();
        }
    }
}
