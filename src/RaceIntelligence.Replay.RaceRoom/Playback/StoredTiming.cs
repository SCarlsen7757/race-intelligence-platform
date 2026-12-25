using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>The timing of the whole field at any moment, from the snapshots before and after it.</summary>
internal static class StoredTiming
{
    /// <summary>Further apart than this, what happened in between is not known, so nothing moves.</summary>
    private static readonly TimeSpan LongestGap = TimeSpan.FromSeconds(1.5);

    /// <summary>Laps. A car that is this far from where it was did not drive there.</summary>
    private const double Jump = 0.1;

    /// <summary>
    /// Cars move evenly between two snapshots. What belongs to a lap changes when the car crosses the line,
    /// so that a car never seems to be a lap behind itself. Everything else, such as positions and gaps, is
    /// that of the snapshot before for the whole field, so that two cars never share a place.
    /// </summary>
    public static SessionStandings At(
        Guid recordingId,
        IReadOnlyDictionary<int, CarHistory> cars,
        TimingSnapshot before,
        TimingSnapshot? after,
        DateTimeOffset time)
    {
        var gap = after?.CapturedAtUtc - before.CapturedAtUtc;
        var next = gap > TimeSpan.Zero && gap <= LongestGap ? after : null;
        var share = next is null ? 0 : Math.Clamp((time - before.CapturedAtUtc) / gap!.Value, 0, 1);
        var later = next?.Cars.ToDictionary(car => car.EntryNumber);

        return new SessionStandings
        {
            RecordingId = recordingId,
            CapturedAtUtc = time,
            // Moves together with the cars. Cars that move while the game's clock stands still would
            // look like a game whose clock has stopped.
            SimulationTime = Between(before.SimulationTime, next?.SimulationTime, share),
            SecondsRemaining = Between(before.SecondsRemaining, next?.SecondsRemaining, share),
            PitWindow = new PitWindow
            {
                Status = before.PitWindowStatus,
                Start = before.PitWindowStart,
                End = before.PitWindowEnd,
                Unit = before.PitWindowUnit,
            },
            RaceLength = new RaceLength
            {
                Laps = before.RaceLengthLaps,
                DurationSeconds = before.RaceLengthSeconds,
                Unit = before.RaceLengthUnit,
            },
            Sectors =
            [
                .. before.SectorStarts.Select((start, i) =>
                    new TrackSector { Start = start, Yellow = before.SectorYellows.ElementAtOrDefault(i) }),
            ],
            Drivers =
            [
                .. before.Cars
                    // One that was stored without a driver is left out, as a live race has none.
                    .Where(car => cars.TryGetValue(car.EntryNumber, out var history) && history.Entry.DriverId is not null)
                    .Select(car => Standing(cars[car.EntryNumber], car, later?.GetValueOrDefault(car.EntryNumber), share, gap)),
            ],
        };
    }

    private static DriverStanding Standing(
        CarHistory car, TimingCar before, TimingCar? after, double share, TimeSpan? gap)
    {
        var place = before.TrackPositionFraction;
        var overTheLine = false;
        if (place is { } from && after?.TrackPositionFraction is { } to)
        {
            var moved = Math.IEEERemainder((double)to - from, 1);
            if (Math.Abs(moved) <= Jump)
            {
                var now = from + moved * share;
                overTheLine = now >= 1;
                place = (float)(now - Math.Floor(now));
            }
        }

        var lap = overTheLine ? after! : before;
        var (last, bestMs, bestSectorsMs) = car.After(lap.CompletedLaps);
        var entry = car.Entry;
        return new DriverStanding
        {
            SimDriverId = RecordedSession.IdOf(entry.DriverId!.Value),
            IsComputer = entry.IsComputer,
            DisplayName = entry.DisplayName,
            CarNumber = entry.CarNumber,
            SimCarId = entry.SimCarId,
            SimCarClassId = entry.SimCarClassId,
            SimManufacturerId = entry.SimManufacturerId,

            TrackPositionFraction = place,
            CompletedLaps = lap.CompletedLaps,
            Sector = lap.Sector,
            CurrentLapTime = ToTime(CurrentLapMs(before, after, share, gap, overTheLine)),
            PreviousLapTime = ToTime(last?.LapTimeMs),
            BestLapTime = ToTime(bestMs),
            CurrentLapValid = lap.CurrentLapValid,
            CurrentSectorTimes = ToTimes(lap.CurrentSectorTimesMs),
            PreviousSectorTimes = ToTimes(last?.SectorTimesMs ?? []),
            BestSectorTimes = ToTimes(bestSectorsMs),

            Position = before.Position,
            PositionInClass = before.PositionInClass,
            GapToCarAhead = ToTime(before.GapToCarAheadMs),
            GapToCarBehind = ToTime(before.GapToCarBehindMs),
            InPitLane = before.InPitLane,
            PitLaneState = before.PitLaneState,
            PitStopStatus = before.PitStopStatus,
            PitStopCount = before.PitStopCount,
            FinishStatus = before.FinishStatus,
            PenaltyCount = before.PenaltyCount,
        };
    }

    /// <summary>The time on this lap, which starts again at the line.</summary>
    private static double? CurrentLapMs(TimingCar before, TimingCar? after, double share, TimeSpan? gap, bool overTheLine)
    {
        if (overTheLine && after?.CurrentLapTimeMs is null)
        {
            return null;
        }

        if (after?.CurrentLapTimeMs is not { } next || before.CurrentLapTimeMs is not { } last || next >= last)
        {
            return Between(before.CurrentLapTimeMs, after?.CurrentLapTimeMs, share);
        }

        var milliseconds = gap!.Value.TotalMilliseconds;
        return overTheLine ? Math.Max(0, next - (1 - share) * milliseconds) : last + share * milliseconds;
    }

    private static double? Between(double? before, double? after, double share) =>
        before is { } from && after is { } to ? from + (to - from) * share : before;

    private static TimeSpan? ToTime(double? milliseconds) =>
        milliseconds is { } value ? TimeSpan.FromMilliseconds(value) : null;

    private static IReadOnlyList<TimeSpan?> ToTimes(float?[] milliseconds) => [.. milliseconds.Select(value => ToTime(value))];
}
