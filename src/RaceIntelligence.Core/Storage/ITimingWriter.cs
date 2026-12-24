namespace RaceIntelligence.Core.Storage;

/// <summary>
/// Stores the timing of every car in a session. When it shows that somebody else has recorded the same session, the
/// two become one.
/// </summary>
public interface ITimingWriter
{
    /// <summary>Skips what is already stored, so a batch may be sent again.</summary>
    /// <returns>How many of the snapshots were new.</returns>
    Task<int> WriteAsync(Guid recordingId, TimingBatch batch, CancellationToken ct);
}

/// <param name="Entries">Everyone that the others name, with the last that is known of them.</param>
/// <param name="Laps">Those that ended before the last of the snapshots. A lap may come again with more known of it.</param>
public sealed record TimingBatch(
    IReadOnlyList<SessionEntry> Entries,
    IReadOnlyList<TimingSnapshot> Snapshots,
    IReadOnlyList<TimedLap> Laps,
    IReadOnlyList<PitVisit> PitVisits);
