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
        Converters = { new FiniteConverter() },
    };

    public static JsonElement ToJson<TDetails>(TDetails details)
        where TDetails : class => JsonSerializer.SerializeToElement(details, Json);

    /// <summary>Returns null when no details were sent.</summary>
    /// <exception cref="JsonException">The JSON is not a <typeparamref name="TDetails"/>.</exception>
    public static TDetails? FromJson<TDetails>(JsonElement? json)
        where TDetails : class => json?.Deserialize<TDetails>(Json);

    /// <summary>
    /// A number too large for a <see cref="float"/> is read as infinity otherwise. That can be stored, but not written as JSON again.
    /// </summary>
    private sealed class FiniteConverter : JsonConverter<float>
    {
        public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetSingle() is var value && float.IsFinite(value) ? value : throw new JsonException("A number is too large.");

        public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
}
