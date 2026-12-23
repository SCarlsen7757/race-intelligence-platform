using System.Text.Json;
using System.Text.Json.Serialization;

namespace RaceIntelligence.RaceRoom.Telemetry;

/// <summary>
/// Converts RaceRoom's details to and from the JSON that shared code carries without reading. The
/// connector and the database both use this, so they cannot disagree on a name.
/// </summary>
public static class RaceRoomDetails
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static JsonElement ToJson<TDetails>(TDetails details)
        where TDetails : class => JsonSerializer.SerializeToElement(details, Json);

    /// <summary>Returns null when no details were sent.</summary>
    /// <exception cref="JsonException">The JSON is not a <typeparamref name="TDetails"/>.</exception>
    public static TDetails? FromJson<TDetails>(JsonElement? json)
        where TDetails : class => json?.Deserialize<TDetails>(Json);
}
