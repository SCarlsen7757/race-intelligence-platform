using MessagePack;

namespace RaceIntelligence.Ingest.Contracts.Telemetry;

/// <summary>
/// The single <see cref="MessagePackSerializerOptions"/> instance every producer/consumer of the
/// telemetry batch wire format must serialize and deserialize with.
/// </summary>
/// <remarks>
/// MessagePack 4 applies nesting and buffering limits by default. A body is one batch, so anything after
/// it is an error and not left unread.
/// </remarks>
public static class TelemetryMessagePackOptions
{
    /// <summary>The shared serializer options for <see cref="TelemetryBatchRequest{TSample}"/> and its members.</summary>
    public static readonly MessagePackSerializerOptions Default =
        MessagePackSerializerOptions.Default with { RejectTrailingData = true };
}
