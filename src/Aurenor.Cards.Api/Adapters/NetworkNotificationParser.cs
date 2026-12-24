using Aurenor.Cards.Domain;
using Newtonsoft.Json;

namespace Aurenor.Cards.Api.Adapters;

/// <summary>Wire format of the card network's chargeback status feed (snake_case JSON array).</summary>
internal sealed class NetworkNotificationDto
{
    [JsonProperty("dispute_id")]
    public Guid DisputeId { get; set; }

    [JsonProperty("network_case_id")]
    public string? NetworkCaseId { get; set; }

    [JsonProperty("status")]
    public string? Status { get; set; }
}

public static class NetworkNotificationParser
{
    public static IReadOnlyList<NetworkUpdate> Parse(string json)
    {
        List<NetworkNotificationDto>? items;
        try
        {
            items = JsonConvert.DeserializeObject<List<NetworkNotificationDto>>(json);
        }
        catch (JsonException e)
        {
            throw new CardException(CardErrorCode.InvalidRequest, "Malformed network notification: " + e.Message);
        }

        return (items ?? new List<NetworkNotificationDto>())
            .Select(i => new NetworkUpdate(i.DisputeId, i.NetworkCaseId ?? "", i.Status ?? ""))
            .ToList();
    }
}
