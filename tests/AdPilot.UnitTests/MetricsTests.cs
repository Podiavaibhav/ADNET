using AdPilot.Domain;

namespace AdPilot.UnitTests;

public class MetricsTests
{
    [Fact]
    public void Ctr_is_clicks_over_impressions()
    {
        Assert.Equal(0.05m, Metrics.Ctr(50, 1000));
    }

    [Fact]
    public void Cpc_cpa_roas_and_roi_use_spend_and_conversions()
    {
        Assert.Equal(2.50m, Metrics.Cpc(250m, 100));
        Assert.Equal(50m, Metrics.Cpa(250m, 5));
        Assert.Equal(4m, Metrics.Roas(1000m, 250m));
        Assert.Equal(3m, Metrics.Roi(1000m, 250m));
    }

    [Fact]
    public void Zero_denominators_return_null_not_infinity()
    {
        Assert.Null(Metrics.Ctr(10, 0));
        Assert.Null(Metrics.Cpc(100m, 0));
        Assert.Null(Metrics.Cpa(100m, 0));
        Assert.Null(Metrics.Roas(100m, 0));
        Assert.Null(Metrics.Roi(100m, 0));
    }

    [Fact]
    public void Roi_can_be_negative()
    {
        Assert.Equal(-0.5m, Metrics.Roi(50m, 100m));
    }
}
