using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector.Abstractions.Buffering;

/// <summary>One ordered archive stream. Samples pass through without another allocation.</summary>
public union ArchiveItem<TSample>(SessionInfo, LapInfo, TSample, SessionTiming, SessionEnded)
    where TSample : class, ITelemetrySample;

/// <summary>The timing of the whole field at one moment, and what has ended since the one before.</summary>
/// <param name="Entries">Everyone that the others name.</param>
public sealed record SessionTiming(
    Guid RecordingId,
    IReadOnlyList<SessionEntry> Entries,
    TimingSnapshot Snapshot,
    IReadOnlyList<TimedLap> Laps,
    IReadOnlyList<PitVisit> PitVisits)
{
    /// <summary>Whether nothing comes after it, so that what it has would be lost with it.</summary>
    public bool IsLast { get; init; }
}

/// <summary>
/// A local queue that sits between an <see cref="ITelemetrySource{TSample}"/> (or the collector consuming
/// it) and the background uploader, absorbing bursts and short network outages.
/// </summary>
/// <remarks>
/// <para>
/// <b>Known gap:</b> the shipping implementation is in-memory only. Buffered samples are lost on
/// a process crash. New samples are dropped during an outage longer than
/// the buffer can absorb. Short outages are covered; longer ones are not.
/// </para>
/// <para>
/// The shape deliberately mirrors <see cref="System.Threading.Channels.Channel{T}"/> so a durable
/// implementation — e.g. SQLite with write-ahead logging — can be substituted with no change to
/// producers or consumers.
/// </para>
/// </remarks>
public interface ITelemetryBuffer<TSample> : IAsyncDisposable
    where TSample : class, ITelemetrySample
{
    /// <summary>
    /// Enqueues an item, and never waits for room. Returns <see langword="false"/> if the item was dropped, in
    /// which case <see cref="BufferMetrics.TotalDropped"/> is incremented.
    /// </summary>
    /// <param name="item">The archive item to enqueue.</param>
    bool TryWrite(ArchiveItem<TSample> item);

    /// <summary>
    /// Waits until an item is available to read, the buffer completes, or
    /// <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <returns><see langword="true"/> if an item is available; <see langword="false"/> if the buffer has completed and is drained.</returns>
    ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Attempts to dequeue an item without blocking.</summary>
    bool TryRead(out ArchiveItem<TSample> item);

    /// <summary>Signals that no further samples will be written. Readers drain remaining samples and then stop.</summary>
    void Complete();

    /// <summary>Current throughput and health counters for this buffer.</summary>
    BufferMetrics Metrics { get; }
}
