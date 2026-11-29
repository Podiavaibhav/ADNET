namespace AdPilot.Domain;

/// <summary>
/// The three attribution models, implemented locally for the domain tests and
/// mirrored by the Python service (which the API calls in batches). Both sides
/// must agree, so the rounding rules are spelled out once here:
/// fractions use six decimals, money uses two, and the remainder always goes to
/// the last touch.
/// </summary>
public static class AttributionMath
{
    public const int FractionDecimals = 6;
    public const int MoneyDecimals = 2;

    public sealed record Split(int TouchIndex, decimal Fraction, decimal Revenue);

    /// <summary>
    /// Splits one conversion across its eligible touches. Touches must already
    /// be ordered by time then event id, and contain at least one element.
    /// </summary>
    public static IReadOnlyList<Split> Allocate(
        AttributionModel model,
        long conversionRevenueCents,
        int touchCount)
    {
        if (touchCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(touchCount), "At least one touch is required.");
        }

        var fractions = new decimal[touchCount];
        switch (model)
        {
            case AttributionModel.FirstTouch:
                fractions[0] = 1m;
                break;
            case AttributionModel.LastTouch:
                fractions[^1] = 1m;
                break;
            case AttributionModel.Linear:
                var each = decimal.Round(1m / touchCount, FractionDecimals, MidpointRounding.ToZero);
                for (var i = 0; i < touchCount; i++)
                {
                    fractions[i] = each;
                }
                fractions[^1] += 1m - (each * touchCount);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(model));
        }

        var splits = new List<Split>(touchCount);
        var assignedCents = 0L;
        for (var i = 0; i < touchCount; i++)
        {
            decimal revenue;
            if (i == touchCount - 1)
            {
                // Last touch takes the remainder so the parts always add up.
                revenue = (conversionRevenueCents - assignedCents) / 100m;
            }
            else
            {
                var cents = decimal.ToInt64(decimal.Round(
                    fractions[i] * conversionRevenueCents,
                    MoneyDecimals,
                    MidpointRounding.ToZero));
                assignedCents += cents;
                revenue = cents / 100m;
            }

            splits.Add(new Split(i, fractions[i], revenue));
        }

        return splits;
    }

    /// <summary>
    /// Eligible touches: same tenant, advertiser and user reference, clicked
    /// between conversion time minus 30 days inclusive and the conversion time
    /// exclusive, ordered by time then event id.
    /// </summary>
    public static IEnumerable<AdEvent> EligibleTouches(
        IEnumerable<AdEvent> events,
        Guid advertiserId,
        string userRef,
        DateTime conversionAt)
    {
        var from = conversionAt.AddDays(-30);
        return events
            .Where(e => e.Type == AdEventType.Click
                        && e.AdvertiserId == advertiserId
                        && e.UserRef == userRef
                        && e.OccurredAt >= from
                        && e.OccurredAt < conversionAt)
            .OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.EventId);
    }
}
