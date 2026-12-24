namespace RaceIntelligence.Core.Storage;

/// <summary>Stores the timing of every car in a session.</summary>
public interface ITimingWriter
{
    /// <summary>Skips what is already stored, so a batch may be sent again.</summary>
    /// <param name="entries">Everyone the cars in <paramref name="snapshots"/> name.</param>
    /// <returns>How many of the snapshots were new.</returns>
    Task<int> WriteAsync(
        Guid recordingId,
        IReadOnlyList<TimingEntry> entries,
        IReadOnlyList<TimingSnapshot> snapshots,
        CancellationToken ct);
}
