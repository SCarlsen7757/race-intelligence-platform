namespace RaceIntelligence.Core.Storage;

/// <summary>Reads the timing of every car in a session.</summary>
public interface ITimingReader
{
    /// <summary>Everybody who was in the timing, with their newest names, in the order of their numbers. Empty when it was not saved.</summary>
    Task<IReadOnlyList<TimedCar>> ListCarsAsync(Guid sessionId, CancellationToken ct);

    /// <summary>
    /// Up to <paramref name="limit"/> snapshots in order, from the beginning or after the one at <paramref name="after"/>.
    /// Whoever they are from, they have the clock and the numbers of the session. When several drivers recorded it they
    /// have no time of the game, because each game has its own.
    /// </summary>
    Task<IReadOnlyList<TimingSnapshot>> ReadAsync(Guid sessionId, DateTimeOffset? after, int limit, CancellationToken ct);
}

/// <summary>How the session went for one car.</summary>
/// <param name="RecordingIds">
/// What its driver recorded. More than one when they lost their connection and came back.
/// </param>
/// <param name="Laps">Those that were completed while somebody recorded, in order.</param>
/// <param name="PitVisits">In order.</param>
public sealed record TimedCar(
    SessionEntry Entry,
    IReadOnlyList<Guid> RecordingIds,
    IReadOnlyList<TimedLap> Laps,
    IReadOnlyList<PitVisit> PitVisits);
