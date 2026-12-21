namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

/// <summary>Core sample fields plus the requested channels available in this simulator.</summary>
/// <param name="SequenceNumber">Collector-assigned, monotonically increasing within the session. The x-axis a chart should trust.</param>
/// <param name="TimestampUtc">Wall-clock capture time.</param>
/// <param name="SimulationTime">In-session time in seconds since the session began.</param>
/// <param name="LapNumber">Lap this sample belongs to.</param>
/// <param name="Sector">Track sector.</param>
/// <param name="Speed">Vehicle speed, m/s.</param>
/// <param name="Throttle">Throttle, 0–1, or <see langword="null"/> if unreported.</param>
/// <param name="Brake">Brake, 0–1, or <see langword="null"/> if unreported.</param>
/// <param name="Clutch">Clutch, 0–1, or <see langword="null"/> if unreported.</param>
/// <param name="Steering">Steering, -1 (full left) to 1 (full right).</param>
/// <param name="Gear">-1 reverse, 0 neutral, greater than 0 forward gear. <see langword="null"/> if unreported.</param>
/// <param name="EngineRpm">Engine speed, rpm.</param>
/// <param name="FuelLeft">Fuel remaining, litres.</param>
/// <param name="Position">Race position, or <see langword="null"/>.</param>
/// <param name="TrackPositionFraction">Position around the lap, 0–1, or <see langword="null"/>.</param>
/// <param name="Channels">
/// The extra channels this request asked for, by name, or <see langword="null"/> when it asked for
/// none.
/// <para>
/// A map rather than more members, because which channels are here is the caller's choice: a sample
/// has a hundred and seventy-five and the fields above are the fifteen every chart starts from. A
/// channel the simulator did not report is absent rather than null — the same rule the rest of this
/// wire follows.
/// </para>
/// </param>
public sealed record TelemetrySampleResponse(
    long SequenceNumber,
    DateTimeOffset TimestampUtc,
    double SimulationTime,
    int LapNumber,
    int Sector,
    float Speed,
    float? Throttle,
    float? Brake,
    float? Clutch,
    float Steering,
    short? Gear,
    float EngineRpm,
    float FuelLeft,
    short? Position,
    float? TrackPositionFraction,
    IReadOnlyDictionary<string, object?>? Channels = null);

/// <summary>The samples recorded for one lap, in the order they were captured.</summary>
/// <param name="LapNumber">The lap read.</param>
/// <param name="Samples">Samples ordered by <see cref="TelemetrySampleResponse.SequenceNumber"/>.</param>
public sealed record LapSamplesResponse(
    int LapNumber,
    IReadOnlyList<TelemetrySampleResponse> Samples);

/// <summary>The samples recorded for the laps a request named.</summary>
/// <param name="SessionId">The session read.</param>
/// <param name="Laps">One entry per requested lap, ascending by <see cref="LapSamplesResponse.LapNumber"/>.</param>
public sealed record TelemetryResponse(
    Guid SessionId,
    IReadOnlyList<LapSamplesResponse> Laps);
