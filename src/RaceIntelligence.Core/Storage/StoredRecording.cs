using System.Text.Json;
using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

/// <summary>What one driver recorded of a session, with its reference names resolved and its laps and samples counted.</summary>
/// <remarks>
/// Not <see cref="SessionInfo"/>, which is what a collector reports. This is what storage can say
/// afterwards: names come from the current reference data, and the counts exist only once laps and
/// samples have been stored.
/// </remarks>
public sealed record StoredRecording
{
    public required Guid RecordingId { get; init; }

    /// <summary>The session that was recorded, which others can have recorded too.</summary>
    public required Guid SessionId { get; init; }

    /// <summary>The driver's car among the entries of the session.</summary>
    public required int EntryNumber { get; init; }

    /// <summary>How far the clock of the driver's computer is ahead of that of the session.</summary>
    public TimeSpan ClockAhead { get; init; }

    public required DateTimeOffset StartedAtUtc { get; init; }

    /// <summary><see langword="null"/> if the collector never reported an end.</summary>
    public DateTimeOffset? EndedAtUtc { get; init; }

    /// <summary>The driver's current name, which may differ from <see cref="PlayerName"/> after a rename.</summary>
    public string? DriverName { get; init; }

    /// <summary>The name reported for this session.</summary>
    public string? PlayerName { get; init; }

    public string? TrackName { get; init; }

    public string? LayoutName { get; init; }

    /// <summary>Sessions with the same id were driven on the same layout, so their laps can be compared.</summary>
    public Guid? LayoutId { get; init; }

    /// <summary><see langword="null"/> if the simulator did not report a length.</summary>
    public double? LayoutLengthMeters { get; init; }

    public string? CarName { get; init; }

    /// <summary>The simulator's raw code. See <see cref="SessionInfo.SessionType"/>.</summary>
    public required SessionType SessionType { get; init; }

    /// <summary>See <see cref="SessionInfo.Details"/>.</summary>
    public JsonElement? Details { get; init; }

    /// <summary>See <see cref="RecordingUploader.DriverMismatch"/>.</summary>
    public bool DriverMismatch { get; init; }

    public required int LapCount { get; init; }

    /// <summary>The fastest valid lap. <see langword="null"/> if no valid lap has a time.</summary>
    public TimeSpan? BestLapTime { get; init; }

    public required int SampleCount { get; init; }
}
