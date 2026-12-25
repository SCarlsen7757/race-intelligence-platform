using System.Collections.Concurrent;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.TestSupport;

namespace RaceIntelligence.Collector.Tests.Support;

/// <summary>
/// A plugin observer that records what it was told, and can be made to fail or to block on demand.
/// </summary>
/// <remarks>
/// Stands in for a whole plugin from the collect loop's point of view. The loop's contract is that
/// plugins are isolated from one another, so most tests here need two of these: one behaving badly
/// and one to prove it was unaffected.
/// </remarks>
internal sealed class RecordingObserver(
    string name,
    TimeSpan? standingsInterval = null)
    : ISessionObserver, ISampleObserver<FakeSample>, IStandingsObserver
{
    private readonly ConcurrentQueue<string> _calls = new();

    public string Name => name;

    /// <summary>Every call this observer received, in order, as "operation" or "operation:detail".</summary>
    public IReadOnlyList<string> Calls => [.. _calls];

    /// <summary>Thrown from whichever operation is named, to prove one plugin failing does not affect another.</summary>
    public string? ThrowOn { get; init; }

    /// <summary>When set, <see cref="OnSample"/> blocks until it is cancelled, as a full queue that waits for room does.</summary>
    public bool BlockInOnSample { get; init; }

    /// <summary>When the last session ended, as this observer was told.</summary>
    public DateTimeOffset? EndedAtUtc { get; private set; }

    public TimeSpan StandingsInterval { get; } = standingsInterval ?? TimeSpan.FromMilliseconds(100);

    public void OnSessionStarted(SessionInfo session, CancellationToken cancellationToken)
    {
        Record("sessionStarted", session.RecordingId.ToString());
    }

    public void OnLapCompleted(LapInfo lap, CancellationToken cancellationToken)
    {
        Record("lapCompleted", lap.LapNumber.ToString());
    }

    public void OnSessionEnded(Guid recordingId, DateTimeOffset occurredAtUtc, CancellationToken cancellationToken)
    {
        EndedAtUtc = occurredAtUtc;
        Record("sessionEnded", recordingId.ToString());
    }

    public void OnSample(FakeSample sample, CancellationToken cancellationToken)
    {
        Record("sample", sample.SequenceNumber.ToString());

        if (BlockInOnSample)
        {
            cancellationToken.WaitHandle.WaitOne();
        }
    }

    public void OnStandings(SessionStandings standings, CancellationToken cancellationToken)
    {
        Record("standings", standings.Drivers.Count.ToString());
    }

    private void Record(string operation, string? detail = null)
    {
        _calls.Enqueue(detail is null ? operation : $"{operation}:{detail}");

        if (string.Equals(ThrowOn, operation, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{name} was told to fail on {operation}.");
        }
    }
}
