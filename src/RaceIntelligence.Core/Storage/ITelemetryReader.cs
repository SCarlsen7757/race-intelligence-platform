namespace RaceIntelligence.Core.Storage;

/// <summary>Reads one simulator's stored samples by channel name.</summary>
public interface ITelemetryReader
{
    /// <summary>Expands a channel or channel group into channel names. An unknown name returns null.</summary>
    IReadOnlyList<string>? ResolveChannelNames(string name);

    /// <summary>
    /// Reads whole laps, or none of them. The laps are counted and read from one consistent view of
    /// the data, because a collector may still be adding samples.
    /// </summary>
    /// <param name="sessionId">The session to read.</param>
    /// <param name="lapNumbers">The laps to read.</param>
    /// <param name="channels">Names from <see cref="ResolveChannelNames"/>.</param>
    /// <param name="maxSamplesPerLap">Refuse to read a lap with more samples than this.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ReadLapsResult> ReadLapsAsync(
        Guid sessionId,
        IReadOnlyList<int> lapNumbers,
        IReadOnlyList<string> channels,
        int maxSamplesPerLap,
        CancellationToken ct);

    /// <summary>
    /// The laps that have samples, ascending. Not the same as <see cref="ISessionReader.ListLapsAsync"/>:
    /// a lap in progress has samples but no summary yet.
    /// </summary>
    Task<IReadOnlyList<int>> ListSampledLapNumbersAsync(Guid sessionId, CancellationToken ct);
}

/// <param name="Channels">The requested channels. One the simulator did not report is absent.</param>
public sealed record StoredSample(
    long SequenceNumber,
    DateTimeOffset Timestamp,
    IReadOnlyDictionary<string, object> Channels);

/// <param name="Samples">In capture order.</param>
public sealed record LapSamples(int LapNumber, IReadOnlyList<StoredSample> Samples);

/// <param name="Laps">One entry per requested lap, in the order requested.</param>
public sealed record LapsRead(IReadOnlyList<LapSamples> Laps);

/// <param name="LapNumbers">The requested laps that have no samples.</param>
public sealed record LapsNotSampled(IReadOnlyList<int> LapNumbers);

public sealed record LapTooLarge(int LapNumber, int SampleCount);

public union ReadLapsResult(LapsRead, LapsNotSampled, LapTooLarge);
