using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>Picks which standings of one session to store, and leaves the account ids out of them.</summary>
internal sealed class TimingRecorder(SessionInfo session)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    // Snapshots do not come exactly on time, and one that is a little early must not be skipped.
    private const double MinSeconds = 0.45;

    private readonly Dictionary<object, TimingEntry> _entries = [];
    private double? _last;
    private int _next;
    private SessionStandings? _skipped;

    public static TimingBatchRequest ToRequest(Guid recordingId, IReadOnlyCollection<SessionTiming> timing) => new(
        SchemaVersion.Current,
        recordingId,
        [.. timing.SelectMany(part => part.Entries).DistinctBy(entry => entry.EntryNumber)],
        [.. timing.Select(part => part.Snapshot)]);

    /// <summary>Null when it is too soon after the last one.</summary>
    public SessionTiming? Add(SessionStandings standings)
    {
        // The game's own time, so that a paused game stores nothing.
        var at = Finite(standings.SimulationTime) ?? standings.CapturedAtUtc.ToUnixTimeMilliseconds() / 1000.0;
        if (_last is { } last && at >= last && at - last < MinSeconds)
        {
            _skipped = standings;
            return null;
        }

        _last = at;
        return ToTiming(standings);
    }

    /// <summary>The last standings, if they were skipped. They have the result of the session.</summary>
    public SessionTiming? Finish() => _skipped is { } standings ? ToTiming(standings) : null;

    private SessionTiming ToTiming(SessionStandings standings)
    {
        _skipped = null;
        var entries = new List<TimingEntry>(standings.Drivers.Count);
        var cars = new List<TimingCar>(standings.Drivers.Count);
        var seen = new HashSet<int>(standings.Drivers.Count);
        foreach (var driver in standings.Drivers)
        {
            var entry = EntryFor(driver, standings.LocalSimDriverId ?? session.SimDriverId);
            if (!seen.Add(entry.EntryNumber))
            {
                // Two cars that nothing tells apart. Storing both would fail for the whole field.
                continue;
            }

            entries.Add(entry);
            cars.Add(ToCar(entry.EntryNumber, driver));
        }

        return new SessionTiming(session.RecordingId, entries, new TimingSnapshot
        {
            SnapshotNumber = _next++,
            CapturedAtUtc = standings.CapturedAtUtc,
            SimulationTime = Finite(standings.SimulationTime),
            SecondsRemaining = Finite(standings.SecondsRemaining),
            RaceLengthLaps = standings.RaceLength?.Laps,
            RaceLengthSeconds = standings.RaceLength?.DurationSeconds,
            RaceLengthUnit = standings.RaceLength?.Unit ?? RaceLengthUnit.Unknown,
            PitWindowStatus = standings.PitWindow?.Status ?? PitWindowStatus.Unavailable,
            PitWindowStart = standings.PitWindow?.Start,
            PitWindowEnd = standings.PitWindow?.End,
            PitWindowUnit = standings.PitWindow?.Unit ?? PitWindowUnit.Unknown,
            SectorStarts = [.. standings.Sectors.Select(sector => sector.Start)],
            SectorYellows = [.. standings.Sectors.Select(sector => sector.Yellow)],
            Cars = cars,
        });
    }

    private TimingEntry EntryFor(DriverStanding driver, string? localDriverId)
    {
        // A slot is given to somebody else when its driver leaves. An account id is not, but only
        // exists online.
        object key = driver.SimDriverId is { } id
            ? (id, driver.SimCarId)
            : (driver.SlotId, driver.DisplayName, driver.SimCarId);
        if (!_entries.TryGetValue(key, out var entry))
        {
            _entries[key] = entry = new TimingEntry
            {
                EntryNumber = _entries.Count,
                IsLocal = driver.SimDriverId is not null && localDriverId is not null
                    ? driver.SimDriverId == localDriverId
                    : driver.SlotId is not null && driver.SlotId == session.SimSlotId,
                DisplayName = driver.DisplayName,
                CarNumber = driver.CarNumber,
                SimCarId = driver.SimCarId,
                SimCarClassId = driver.SimCarClassId,
                SimManufacturerId = driver.SimManufacturerId,
            };
        }

        return entry;
    }

    private static TimingCar ToCar(int entryNumber, DriverStanding driver) => new()
    {
        EntryNumber = entryNumber,
        Position = driver.Position,
        PositionInClass = driver.PositionInClass,
        CompletedLaps = driver.CompletedLaps,
        TrackPositionFraction = driver.TrackPositionFraction,
        Sector = driver.Sector,
        CurrentLapTimeMs = ToMs(driver.CurrentLapTime),
        PreviousLapTimeMs = ToMs(driver.PreviousLapTime),
        BestLapTimeMs = ToMs(driver.BestLapTime),
        CurrentLapValid = driver.CurrentLapValid,
        CurrentSectorTimesMs = [.. driver.CurrentSectorTimes.Select(ToMs)],
        PreviousSectorTimesMs = [.. driver.PreviousSectorTimes.Select(ToMs)],
        BestSectorTimesMs = [.. driver.BestSectorTimes.Select(ToMs)],
        GapToCarAheadMs = ToMs(driver.GapToCarAhead),
        GapToCarBehindMs = ToMs(driver.GapToCarBehind),
        InPitLane = driver.InPitLane,
        PitLaneState = driver.PitLaneState,
        PitStopStatus = driver.PitStopStatus,
        PitStopCount = driver.PitStopCount,
        FinishStatus = driver.FinishStatus,
        PenaltyCount = driver.PenaltyCount,
    };

    // A clock that is not a number can be stored, but not be sent on as JSON.
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;

    private static float? ToMs(TimeSpan? time) => (float?)time?.TotalMilliseconds;
}
