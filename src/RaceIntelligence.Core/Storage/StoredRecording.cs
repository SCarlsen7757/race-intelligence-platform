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

    /// <summary>Ours, and the same in every session.</summary>
    public required Guid DriverId { get; init; }

    /// <summary>The simulator's id of the driver, such as that of a RaceRoom account.</summary>
    public required string SimDriverId { get; init; }

    /// <summary>The driver's newest name, which can be from a later session.</summary>
    public required string DriverName { get; init; }

    public string? CarName { get; init; }

    /// <summary>See <see cref="SessionInfo.Details"/>.</summary>
    public JsonElement? Details { get; init; }

    /// <summary>See <see cref="RecordingUploader.DriverMismatch"/>.</summary>
    public bool DriverMismatch { get; init; }

    public required int LapCount { get; init; }

    /// <summary>The fastest valid lap. <see langword="null"/> if no valid lap has a time.</summary>
    public TimeSpan? BestLapTime { get; init; }

    /// <summary>Whether any sample is stored. The timing can have laps without.</summary>
    public required bool HasTelemetry { get; init; }
}
