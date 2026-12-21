using Microsoft.EntityFrameworkCore.Storage;

namespace RaceIntelligence.Persistence.Core.Repositories;

public interface ITelemetryReader
{
    /// <summary>Expand a channel or group into public names. Unknown names return null.</summary>
    IReadOnlyList<string>? ResolveChannelNames(string name);

    /// <summary>Counts and projected samples must use a consistent snapshot during ingestion.</summary>
    Task<IDbContextTransaction> BeginReadAsync(CancellationToken ct);

    Task<IReadOnlyDictionary<int, int>> CountForLapsAsync(
        Guid sessionId, IReadOnlyList<int> lapNumbers, CancellationToken ct);

    Task<IReadOnlyList<ProjectedSample>> ListForLapsAsync(
        Guid sessionId, IReadOnlyList<int> lapNumbers, IReadOnlyList<string> channels, CancellationToken ct);

    Task<IReadOnlyList<int>> ListSampledLapNumbersAsync(Guid sessionId, CancellationToken ct);
}

/// <summary>
/// The canonical scalar channels of one telemetry sample.
/// </summary>
public sealed record LapSample(
    long SequenceNumber,
    DateTimeOffset Timestamp,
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
    float? TrackPositionFraction);

/// <summary>A sample and its optional channel values from the same database row.</summary>
public sealed record ProjectedSample(LapSample Sample, IReadOnlyDictionary<string, object?>? Channels);
