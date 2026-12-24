namespace RaceIntelligence.Core.Storage;

/// <summary>Reads the timing of every car in a session.</summary>
public interface ITimingReader
{
    Task<IReadOnlyList<TimingEntry>> ListEntriesAsync(Guid sessionId, CancellationToken ct);

    /// <summary>Up to <paramref name="limit"/> snapshots in order, from <paramref name="from"/> on.</summary>
    Task<IReadOnlyList<TimingSnapshot>> ReadAsync(Guid sessionId, int from, int limit, CancellationToken ct);
}
