using System.Text.Json;
using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Read.Api.Features.ListLaps;

/// <summary>One lap's summary statistics.</summary>
/// <param name="LapNumber">The lap's number within its session.</param>
/// <param name="LapTimeMs">Lap time in milliseconds, or <see langword="null"/> if the lap never completed.</param>
/// <param name="IsValid">Whether the simulator considered the lap valid.</param>
/// <param name="Details">What this simulator reports about a lap that others may not.</param>
public sealed record LapResponse(
    int LapNumber,
    double? LapTimeMs,
    bool IsValid,
    JsonElement? Details);

internal static class LapMapping
{
    /// <summary>One lap summary.</summary>
    /// <remarks>
    /// <see cref="LapInfo.LapTime"/> is a <see cref="TimeSpan"/> and becomes milliseconds here, matching the <c>...Ms</c> convention the live contracts already
    /// use. A JSON duration has no agreed representation, and the dashboard already has exactly one
    /// habit for reading them.
    /// </remarks>
    public static LapResponse ToResponse(this LapInfo lap) => new(
        lap.LapNumber,
        lap.LapTime?.TotalMilliseconds,
        lap.IsValid,
        lap.Details);
}
