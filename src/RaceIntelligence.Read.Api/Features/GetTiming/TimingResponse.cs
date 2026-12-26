using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Features.GetTiming;

/// <summary>How the session went for one driver.</summary>
/// <param name="RecordingIds">What its driver recorded. Empty for somebody without telemetry.</param>
/// <param name="DriverId">The same in every session, whatever the driver is called. It is ours, and not that of the simulator.</param>
/// <param name="DisplayName">The driver's newest name.</param>
/// <param name="IsComputer">Whether the game drove it, and not a player.</param>
/// <param name="Position">The last that was reported.</param>
/// <param name="GridPosition">Null when the car was not seen before the end of its first lap.</param>
/// <param name="CompletedLaps">Also those from before the recording began, which are not in <paramref name="Laps"/>.</param>
/// <param name="Laps">Those that were completed while the session was recorded, in order.</param>
public sealed record CarTiming(
    int EntryNumber,
    IReadOnlyList<Guid> RecordingIds,
    Guid DriverId,
    string DisplayName,
    bool IsComputer,
    int? CarNumber,
    string? SimCarId,
    string? SimCarClassId,
    string? SimLiveryId,
    int? Position,
    int? PositionInClass,
    int? GridPosition,
    int? CompletedLaps,
    DriverFinishStatus FinishStatus,
    IReadOnlyList<LapTiming> Laps,
    IReadOnlyList<PitVisitTiming> PitVisits)
{
    /// <param name="car">What is stored of it.</param>
    /// <param name="start">When the timing began, by the clock of the session. Null to go by that of the game.</param>
    internal static CarTiming From(TimedCar car, DateTimeOffset? start) => new(
        car.Entry.EntryNumber,
        car.RecordingIds,
        car.Entry.DriverId,
        car.Entry.DisplayName,
        car.Entry.IsComputer,
        car.Entry.CarNumber,
        car.Entry.SimCarId,
        car.Entry.SimCarClassId,
        car.Entry.SimLiveryId,
        car.Entry.Position,
        car.Entry.PositionInClass,
        car.Entry.GridPosition,
        car.Entry.CompletedLaps,
        car.Entry.FinishStatus,
        [
            .. car.Laps.Select(lap => new LapTiming(
                lap.LapNumber, start is null ? lap.GameSeconds : (lap.CrossedAtUtc - start)?.TotalSeconds, lap.Position, lap.LapTimeMs, lap.SectorTimesMs, lap.IsValid)),
        ],
        [.. car.PitVisits.Select(visit => new PitVisitTiming(visit.InLap, visit.OutLap, visit.Seconds, visit.Stopped))]);
}

/// <summary>One completed lap. What was not seen of it is null.</summary>
/// <param name="CrossedAt">When it ended, in seconds since the timing began.</param>
/// <param name="Position">At the end of it.</param>
/// <param name="SectorMs">Cumulative, so the last is the whole lap.</param>
public sealed record LapTiming(
    int LapNumber,
    double? CrossedAt,
    int? Position,
    float? LapTimeMs,
    float?[] SectorMs,
    bool? IsValid);

/// <summary>One time through the pit lane, seen from one end to the other.</summary>
/// <param name="InLap">The lap it came in on.</param>
/// <param name="OutLap">The lap it went out on.</param>
/// <param name="Seconds">How long it was in the pit lane.</param>
/// <param name="Stopped">Whether it stood still.</param>
public sealed record PitVisitTiming(int InLap, int OutLap, double Seconds, bool Stopped);
