using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Read.Api.Features.ListLaps;

/// <summary>One lap's summary statistics.</summary>
/// <remarks>
/// Speeds are metres per second, as stored — the canonical unit throughout the platform. Converting
/// for display is the dashboard's job, and doing it here would put two unit conventions on one wire.
/// </remarks>
/// <param name="LapNumber">The lap's number within its session.</param>
/// <param name="LapTimeMs">Lap time in milliseconds, or <see langword="null"/> if the lap never completed.</param>
/// <param name="FuelUsed">Fuel consumed over the lap, in litres, if known.</param>
/// <param name="AvgSpeed">Average speed over the lap, in m/s, if known.</param>
/// <param name="MaxSpeed">Maximum speed during the lap, in m/s, if known.</param>
/// <param name="IsValid">Whether the simulator considered the lap valid.</param>
public sealed record LapResponse(
    int LapNumber,
    double? LapTimeMs,
    float? FuelUsed,
    float? AvgSpeed,
    float? MaxSpeed,
    bool IsValid);

internal static class LapMapping
{
    /// <summary>One lap summary.</summary>
    /// <remarks>
    /// <see cref="Lap.LapTime"/> is a <see cref="TimeSpan"/> in an <c>interval</c> column and
    /// becomes milliseconds here, matching the <c>...Ms</c> convention the live contracts already
    /// use. A JSON duration has no agreed representation, and the dashboard already has exactly one
    /// habit for reading them.
    /// </remarks>
    public static LapResponse ToResponse(this Lap lap) => new(
        lap.LapNumber,
        lap.LapTime?.TotalMilliseconds,
        lap.FuelUsed,
        lap.AvgSpeed,
        lap.MaxSpeed,
        lap.IsValid);
}
