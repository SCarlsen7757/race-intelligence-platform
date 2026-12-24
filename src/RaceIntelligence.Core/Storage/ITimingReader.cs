namespace RaceIntelligence.Core.Storage;

/// <summary>Reads the timing of every car in a session.</summary>
public interface ITimingReader
{
    /// <summary>Everybody who was in the timing, in the order of their numbers. Empty when it was not saved.</summary>
    Task<IReadOnlyList<TimedCar>> ListCarsAsync(Guid sessionId, CancellationToken ct);

    /// <summary>Up to <paramref name="limit"/> snapshots in order, from <paramref name="from"/> on.</summary>
    Task<IReadOnlyList<TimingSnapshot>> ReadAsync(Guid sessionId, int from, int limit, CancellationToken ct);
}

/// <summary>How the session went for one car.</summary>
/// <param name="HasTelemetry">Whether its driver recorded the session.</param>
/// <param name="Laps">Those that were completed while somebody recorded, in order.</param>
/// <param name="PitVisits">In order.</param>
public sealed record TimedCar(
    SessionEntry Entry,
    bool HasTelemetry,
    IReadOnlyList<TimedLap> Laps,
    IReadOnlyList<PitVisit> PitVisits);
