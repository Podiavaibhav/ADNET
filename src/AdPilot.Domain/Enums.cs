namespace AdPilot.Domain;

/// <summary>
/// The three product roles. Stored as a string so the database and the API
/// contract use the same readable values.
/// </summary>
public static class Roles
{
    public const string AgencyAdmin = "AgencyAdmin";
    public const string CampaignManager = "CampaignManager";
    public const string AdvertiserViewer = "AdvertiserViewer";

    public static readonly string[] All = [AgencyAdmin, CampaignManager, AdvertiserViewer];

    public static bool IsValid(string role) => All.Contains(role, StringComparer.Ordinal);

    public static bool CanWriteCampaigns(string role) =>
        role is AgencyAdmin or CampaignManager;

    public static bool CanManageTenant(string role) => role is AgencyAdmin;
}

public enum CampaignStatus
{
    Draft,
    Active,
    Paused,
    Completed,
}

public enum Channel
{
    Search,
    Social,
    Display,
    Video,
}

public enum AdEventType
{
    Impression,
    Click,
    Conversion,
}

public enum AttributionModel
{
    FirstTouch,
    LastTouch,
    Linear,
}

public enum AttributionRunStatus
{
    Running,
    Succeeded,
    Failed,
}

public enum FailedEventStatus
{
    Pending,
    Retried,
    Resolved,
}

/// <summary>
/// Strings used in API payloads, query strings and audit rows. Keeping one
/// mapping avoids the "Search" versus "search" drift between layers.
/// </summary>
public static class EnumText
{
    public static string ToApi(this CampaignStatus value) => value.ToString();

    public static string ToApi(this Channel value) => value.ToString();

    public static string ToApi(this AttributionModel value) => value switch
    {
        AttributionModel.FirstTouch => "first-touch",
        AttributionModel.LastTouch => "last-touch",
        _ => "linear",
    };

    public static bool TryParseChannel(string? text, out Channel channel) =>
        Enum.TryParse(text, ignoreCase: true, out channel) && !int.TryParse(text, out _);

    public static bool TryParseModel(string? text, out AttributionModel model)
    {
        model = text?.ToLowerInvariant() switch
        {
            "first-touch" or "first" or "firsttouch" => AttributionModel.FirstTouch,
            "last-touch" or "last" or "lasttouch" => AttributionModel.LastTouch,
            "linear" => AttributionModel.Linear,
            _ => (AttributionModel)(-1),
        };
        return Enum.IsDefined(model);
    }
}
