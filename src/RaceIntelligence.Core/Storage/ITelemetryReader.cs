namespace RaceIntelligence.Core.Storage;

/// <summary>Reads one simulator's stored samples by channel name.</summary>
public interface ITelemetryReader
{
    /// <summary>Expands a channel or channel group into channel names. An unknown name returns null.</summary>
    IReadOnlyList<string>? ResolveChannelNames(string name);

    /// <summary>Whether a channel holds numbers, so that one value can be higher than another.</summary>
    bool IsNumber(string channel);

    /// <summary>
    /// Reads whole laps, or none of them. The laps are counted and read from one consistent view of
    /// the data, because a collector may still be adding samples.
    /// </summary>
    /// <param name="recordingId">The recording to read.</param>
    /// <param name="lapNumbers">The laps to read.</param>
    /// <param name="channels">Names from <see cref="ResolveChannelNames"/>.</param>
    /// <param name="maxSamplesPerLap">Refuse to read a lap with more samples than this.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ReadLapsResult> ReadLapsAsync(
        Guid recordingId,
        IReadOnlyList<int> lapNumbers,
        IReadOnlyList<string> channels,
        int maxSamplesPerLap,
        CancellationToken ct);

    /// <summary>
    /// Reads one part in <paramref name="every"/> of the samples of these laps, for how often something is the case over
    /// many of them. They are taken in runs of a few that follow each other, so that what is worked out from neighbours,
    /// such as an acceleration, still can be.
    /// </summary>
    /// <param name="recordingId">The recording to read.</param>
    /// <param name="lapNumbers">The laps to read.</param>
    /// <param name="channels">Names from <see cref="ResolveChannelNames"/>.</param>
    /// <param name="every">One reads all of them, and two reads half of them.</param>
    /// <param name="maxSamples">Refuse to read more than this from all of the laps together.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<ReadSomeOfLapsResult> ReadSomeOfLapsAsync(
        Guid recordingId,
        IReadOnlyList<int> lapNumbers,
        IReadOnlyList<string> channels,
        int every,
        int maxSamples,
        CancellationToken ct);

    /// <summary>
    /// Reads a whole recording in steps of the same number of samples, for how something changes over
    /// the laps. A step never has samples of two laps.
    /// </summary>
    /// <param name="recordingId">The recording to read.</param>
    /// <param name="channels">Read from the last sample of every step.</param>
    /// <param name="highest">The highest of each step. All of them are numbers, and none is in <paramref name="channels"/>.</param>
    /// <param name="steps">How many steps, and one more for each lap at most.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<RecordingTrend> ReadTrendAsync(
        Guid recordingId,
        IReadOnlyList<string> channels,
        IReadOnlyList<string> highest,
        int steps,
        CancellationToken ct);

    /// <summary>
    /// The laps that have samples, ascending. Not the same as <see cref="IRecordingReader.ListLapsAsync"/>:
    /// a lap in progress has samples but no summary yet.
    /// </summary>
    Task<IReadOnlyList<int>> ListSampledLapNumbersAsync(Guid recordingId, CancellationToken ct);

    /// <summary>
    /// How many samples there are, without reading them. Samples are only ever added, so as long as it is the same number,
    /// they are the same samples.
    /// </summary>
    /// <param name="recordingId">The recording to look at.</param>
    /// <param name="lapNumbers">Count only these laps, each named once. Null counts the whole recording.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<long> CountStoredSamplesAsync(Guid recordingId, IReadOnlyList<int>? lapNumbers, CancellationToken ct);
}

/// <summary>
/// One lap's samples, one list per channel. A lap is thousands of samples, and naming every channel in each of them
/// would make the answer to a browser four times as large.
/// </summary>
/// <param name="SampleCount">How many samples were read, which is the length of every list.</param>
/// <param name="Channels">
/// The requested channels in capture order, with null where a sample has no value. A channel without any is absent.
/// </param>
public sealed record LapSamples(
    int LapNumber,
    int SampleCount,
    IReadOnlyDictionary<string, IReadOnlyList<object?>> Channels);

/// <param name="Laps">One entry per requested lap, in the order requested.</param>
public sealed record LapsRead(IReadOnlyList<LapSamples> Laps);

/// <param name="LapNumbers">The requested laps that have no samples.</param>
public sealed record LapsNotSampled(IReadOnlyList<int> LapNumbers);

/// <summary>A recording in steps, in the order they were recorded.</summary>
/// <param name="LapNumbers">The lap of each step. Empty when there is no telemetry.</param>
/// <param name="Channels">
/// One list for each channel, as long as <paramref name="LapNumbers"/>, with null where a step has no
/// value. A channel without any is absent.
/// </param>
public sealed record RecordingTrend(
    IReadOnlyList<int> LapNumbers,
    IReadOnlyDictionary<string, IReadOnlyList<object?>> Channels);

public sealed record LapTooLarge(int LapNumber, int SampleCount);

public union ReadLapsResult(LapsRead, LapsNotSampled, LapTooLarge);

/// <param name="SampleCount">How many samples it would be.</param>
public sealed record TooManySamples(int SampleCount);

public union ReadSomeOfLapsResult(LapsRead, LapsNotSampled, TooManySamples);
