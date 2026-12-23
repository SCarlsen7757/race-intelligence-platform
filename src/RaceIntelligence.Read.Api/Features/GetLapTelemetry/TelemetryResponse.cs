using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

/// <param name="SequenceNumber">Increases within the session. The order a chart should trust.</param>
/// <param name="TimestampUtc">Wall-clock capture time.</param>
/// <param name="Channels">
/// The channels the request asked for, by name. One the simulator did not report is absent. There
/// are no fixed channels, because which exist is up to the simulator.
/// </param>
public sealed record TelemetrySampleResponse(
    long SequenceNumber,
    DateTimeOffset TimestampUtc,
    IReadOnlyDictionary<string, object> Channels);

/// <param name="LapNumber">The lap read.</param>
/// <param name="Samples">Ordered by <see cref="TelemetrySampleResponse.SequenceNumber"/>.</param>
public sealed record LapSamplesResponse(
    int LapNumber,
    IReadOnlyList<TelemetrySampleResponse> Samples);

/// <param name="SessionId">The session read.</param>
/// <param name="Laps">One entry per requested lap, ascending by <see cref="LapSamplesResponse.LapNumber"/>.</param>
public sealed record TelemetryResponse(
    Guid SessionId,
    IReadOnlyList<LapSamplesResponse> Laps)
{
    internal static TelemetryResponse From(Guid sessionId, IReadOnlyList<LapSamples> laps) => new(
        sessionId,
        [
            .. laps.Select(lap => new LapSamplesResponse(
                lap.LapNumber,
                [.. lap.Samples.Select(s => new TelemetrySampleResponse(s.SequenceNumber, s.Timestamp, s.Channels))])),
        ]);
}
