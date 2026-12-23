using System.Text.Json;
using System.Text.Unicode;
using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Web.Features.PublishTelemetry;

/// <summary>
/// The one check the hub makes on telemetry it does not understand.
/// </summary>
/// <remarks>
/// The payload is written into viewers' messages as it stands, so anything that is not a complete
/// JSON object would corrupt the message around it, and a stray byte that is not UTF-8 would make
/// every browser watching drop its connection.
/// </remarks>
public static class LiveCarPayload
{
    /// <summary>Checks a car frame before any of it is passed on.</summary>
    /// <exception cref="InvalidDataException">The rate is unknown, or the payload is not a JSON object.</exception>
    public static void ThrowIfInvalid(LiveCarFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (!Enum.IsDefined(frame.Rate))
        {
            throw new InvalidDataException($"A car frame has the unknown rate {(int)frame.Rate}.");
        }

        if (!IsJsonObject(frame.Payload.Span))
        {
            throw new InvalidDataException("A car frame's payload is not a JSON object.");
        }
    }

    private static bool IsJsonObject(ReadOnlySpan<byte> payload)
    {
        // Checked separately because the JSON reader does not look at the bytes inside a string.
        if (!Utf8.IsValid(payload))
        {
            return false;
        }

        var reader = new Utf8JsonReader(payload);

        try
        {
            if (!reader.Read() || reader.TokenType is not JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read())
            {
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
