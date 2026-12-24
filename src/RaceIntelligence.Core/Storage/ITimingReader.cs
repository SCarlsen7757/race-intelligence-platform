namespace RaceIntelligence.Core.Storage;

/// <summary>Reads the timing of every car in a session.</summary>
public interface ITimingReader
{
    Task<IReadOnlyList<TimingEntry>> ListEntriesAsync(Guid recordingId, CancellationToken ct);

    /// <summary>Up to <paramref name="limit"/> snapshots in order, from <paramref name="from"/> on.</summary>
    Task<IReadOnlyList<TimingSnapshot>> ReadAsync(Guid recordingId, int from, int limit, CancellationToken ct);

    /// <summary>Every car in every snapshot, in the order they were taken, with only what its laps are worked out from.</summary>
    IAsyncEnumerable<TimingMoment> ReadMomentsAsync(Guid recordingId);
}

/// <summary>One car at one moment. Fields of <paramref name="Car"/> that say nothing about its laps are left empty.</summary>
public sealed record TimingMoment(int SnapshotNumber, DateTimeOffset CapturedAtUtc, double? SimulationTime, TimingCar Car);
