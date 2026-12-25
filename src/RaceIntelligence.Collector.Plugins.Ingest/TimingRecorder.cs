using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>
/// Picks which standings of one session to store. The laps are worked out from all of them.
/// </summary>
internal sealed class TimingRecorder(SessionInfo session)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    // Snapshots do not come exactly on time, and one that is a little early must not be skipped.
    private const double MinSeconds = 0.45;

    /// <summary>In the entries of the driver whose computer this is, whatever the game calls them.</summary>
    private static readonly object OwnCar = new();

    private readonly Dictionary<object, int> _numbers = new() { [OwnCar] = SessionEntry.Own };
    private readonly Dictionary<int, CarLaps> _cars = [];
    private readonly List<TimedLap> _laps = [];
    private readonly List<PitVisit> _visits = [];

    /// <summary>Everybody who was seen since the last timing.</summary>
    private readonly HashSet<int> _seen = [];
    private readonly SessionTime _time = new();
    private double? _last;
    private int _next;
    private int _nextNumber = SessionEntry.Own + 1;
    private TimingSnapshot? _newest;
    private TimingSnapshot? _skipped;

    public static TimingBatchRequest ToRequest(Guid recordingId, IReadOnlyCollection<SessionTiming> timing) => new(
        SchemaVersion.Current,
        recordingId,
        // The last that is known of each.
        [.. timing.SelectMany(part => part.Entries).Reverse().DistinctBy(entry => entry.EntryNumber).OrderBy(entry => entry.EntryNumber)],
        [.. timing.Select(part => part.Snapshot)],
        [.. timing.SelectMany(part => part.Laps)],
        [.. timing.SelectMany(part => part.PitVisits)]);

    /// <summary>Null when it is too soon after the last one. A lap that has ended then comes with the next.</summary>
    public SessionTiming? Add(SessionStandings standings)
    {
        var snapshot = _newest = Follow(standings);

        // The game's own time, so that a paused game stores nothing.
        var at = Finite(standings.SimulationTime) ?? standings.CapturedAtUtc.ToUnixTimeMilliseconds() / 1000.0;
        if (_last is { } last && at >= last && at - last < MinSeconds)
        {
            _skipped = snapshot;
            return null;
        }

        _last = at;
        return ToTiming(snapshot);
    }

    /// <summary>What has not been stored of the end of the session. It has the result.</summary>
    public SessionTiming? Finish()
    {
        var known = _laps.Count;
        CloseAllBut([]);
        if (_laps.Count > known)
        {
            _skipped ??= _newest;
        }

        return _skipped is { } snapshot ? ToTiming(snapshot) with { IsLast = true } : null;
    }

    /// <summary>For a timing that could not be sent. A lap is only worked out once, so it then goes with the next.</summary>
    public void PutBack(SessionTiming timing)
    {
        _laps.InsertRange(0, timing.Laps);
        _visits.InsertRange(0, timing.PitVisits);
        _seen.UnionWith(timing.Entries.Select(entry => entry.EntryNumber));
        _skipped ??= timing.Snapshot;
    }

    /// <summary>For cars of which nothing more comes, at least for now.</summary>
    private void CloseAllBut(HashSet<int> here)
    {
        foreach (var (number, car) in _cars)
        {
            if (!here.Contains(number) && car.Close())
            {
                _seen.Add(number);
            }
        }
    }

    private SessionTiming ToTiming(TimingSnapshot snapshot)
    {
        _skipped = null;
        _seen.UnionWith(snapshot.Cars.Select(car => car.EntryNumber));
        var timing = new SessionTiming(
            session.RecordingId,
            [.. _seen.Order().Select(number => _cars[number].Entry)],
            snapshot with { SnapshotNumber = _next++ },
            [.. _laps],
            [.. _visits]);
        _laps.Clear();
        _visits.Clear();
        _seen.Clear();
        return timing;
    }

    /// <summary>Works out what happened since the last standings. The snapshot gets its number when it is stored.</summary>
    private TimingSnapshot Follow(SessionStandings standings)
    {
        _time.MoveTo(standings.CapturedAtUtc, Finite(standings.SimulationTime));
        var cars = new List<TimingCar>(standings.Drivers.Count);
        var here = new HashSet<int>(standings.Drivers.Count);
        foreach (var driver in standings.Drivers)
        {
            var number = NumberOf(driver, standings.LocalSimDriverId ?? session.SimDriverId);
            if (!here.Add(number))
            {
                // Two cars that nothing tells apart. Storing both would fail for the whole field.
                continue;
            }

            if (!_cars.TryGetValue(number, out var car))
            {
                _cars[number] = car = new CarLaps(number, _laps, _visits);
            }

            car.Add(_time.Seconds, standings.CapturedAtUtc, driver);
            _seen.Add(number);
            cars.Add(ToCar(number, driver));
        }

        CloseAllBut(here);

        return new TimingSnapshot
        {
            SnapshotNumber = -1,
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
        };
    }

    private int NumberOf(DriverStanding driver, string? localDriverId)
    {
        var own = driver.SimDriverId is not null && localDriverId is not null
            ? driver.SimDriverId == localDriverId
            : driver.SlotId is not null && driver.SlotId == session.SimSlotId;

        // A slot is given to somebody else when its driver leaves. An account id is not, but only
        // exists online, and the game can have it later than the driver.
        object inSlot = (driver.SlotId, driver.DisplayName, driver.SimCarId);
        object[] keys = own ? [OwnCar] : driver.SimDriverId is { } id ? [(id, driver.SimCarId), inSlot] : [inSlot];
        foreach (var key in keys)
        {
            if (!_numbers.TryGetValue(key, out var number) || (!own && IsSomebodyElse(number)))
            {
                continue;
            }

            if (own || driver.CompletedLaps != 0 || !_cars.TryGetValue(number, out var car) || !(car.Entry.CompletedLaps > 0))
            {
                return Known(number);
            }

            car.Replace();
            _seen.Add(number);
            break;
        }

        return Known(_nextNumber++);

        bool IsSomebodyElse(int number) => driver.SimDriverId is { } id
            && _cars.TryGetValue(number, out var car) && car.Entry.SimDriverId is { } known && known != id;

        int Known(int number)
        {
            foreach (var key in keys)
            {
                _numbers[key] = number;
            }

            return number;
        }
    }

    private static TimingCar ToCar(int entryNumber, DriverStanding driver) => new()
    {
        EntryNumber = entryNumber,
        Position = driver.Position,
        PositionInClass = driver.PositionInClass,
        CompletedLaps = driver.CompletedLaps,
        TrackPositionFraction = driver.TrackPositionFraction,
        Sector = driver.Sector,
        CurrentLapTimeMs = driver.CurrentLapTime.ToMs(),
        CurrentLapValid = driver.CurrentLapValid,
        CurrentSectorTimesMs = driver.CurrentSectorTimes.ToMs(),
        GapToCarAheadMs = driver.GapToCarAhead.ToMs(),
        GapToCarBehindMs = driver.GapToCarBehind.ToMs(),
        InPitLane = driver.InPitLane,
        PitLaneState = driver.PitLaneState,
        PitStopStatus = driver.PitStopStatus,
        PitStopCount = driver.PitStopCount,
        FinishStatus = driver.FinishStatus,
        PenaltyCount = driver.PenaltyCount,
    };

    // A clock that is not a number can be stored, but not be sent on as JSON.
    private static double? Finite(double? value) => value is { } number && double.IsFinite(number) ? number : null;
}
