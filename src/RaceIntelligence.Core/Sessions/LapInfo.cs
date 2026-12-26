using System.Text.Json;

namespace RaceIntelligence.Core.Sessions;

/// <summary>
/// Summary statistics for a single completed (or in-progress) lap.
/// </summary>
public sealed record LapInfo
{
    /// <summary>The recording that this lap belongs to.</summary>
    public required Guid RecordingId { get; init; }

    /// <summary>The lap number within the session.</summary>
    public required int LapNumber { get; init; }

    /// <summary>Total lap time, if the lap was completed.</summary>
    public TimeSpan? LapTime { get; init; }

    /// <summary>Whether the simulator considered this a valid lap (e.g. not cut, not aborted).</summary>
    public bool IsValid { get; init; }

    /// <summary>What this simulator reports about a lap that others may not. See <see cref="SessionInfo.Details"/>.</summary>
    public JsonElement? Details { get; init; }
}
