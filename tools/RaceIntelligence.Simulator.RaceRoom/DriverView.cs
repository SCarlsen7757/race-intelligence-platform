using System.Text.Json;
using RaceIntelligence.Core.Games;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>What the game of one driver reports about the race, at the moment that the race has come to.</summary>
internal sealed class DriverView
{
    private readonly SimulationOptions _options;
    private readonly Race _race;
    private readonly RaceCar _me;
    private readonly CarTelemetry _telemetry;
    private readonly SampleTimes _times;
    private bool _windowsReported;
    private int _laps;
    private double _sampledAt = -1;

    public DriverView(SimulationOptions simulation, Race of, int slot, Guid sessionId, DateTimeOffset start)
    {
        _options = simulation;
        _race = of;
        _me = of.Cars[slot];
        _telemetry = new CarTelemetry(of, _me);
        _times = new SampleTimes(of.Draw, slot);
        Session = Describe(simulation, _me, sessionId, start);
    }

    public static GameVersionIdentity Version { get; } = new()
    {
        Game = RaceRoomGame.Identity,
        ApiVersionMajor = 3,
        ApiVersionMinor = 5,
        ConnectorVersion = GameVersionIdentity.SimulatorConnector,
    };

    public SessionInfo Session { get; }

    /// <summary>The moment that it is in the race, which runs ahead of the clock on the wall when it is sped up.</summary>
    public DateTimeOffset Now => Session.StartedAtUtc + TimeSpan.FromSeconds(_race.Time);

    /// <summary>Follows the car through the step that the race has just taken.</summary>
    public void Advance() => _telemetry.Advance();

    /// <summary>Forgets the laps so far, for somebody who has just joined.</summary>
    public void Join()
    {
        _laps = _me.CompletedLaps;
        _times.SkipTo(_race.Time);
    }

    /// <summary>The next sample that was taken up to now. The last step can have had none, or two.</summary>
    public RaceRoomReading? NextSample()
    {
        if (_times.Next > _race.Time + 1e-9)
        {
            return null;
        }

        var time = _sampledAt = _times.Take();
        var windows = _windowsReported ? null : _telemetry.Windows;
        _windowsReported = true;
        return new RaceRoomReading(_telemetry.ToSample(
            Session.SessionId, Session.StartedAtUtc + TimeSpan.FromSeconds(time), _options.Clock + time, Math.Max(0, _race.Time - time)), windows)
        {
            Clock = new SessionClock((float)_race.SecondsLeft, ExtraLap: false),
        };
    }

    /// <summary>
    /// A lap that was completed since the last time that this was asked. As in the connector it comes after
    /// the first sample of the new lap.
    /// </summary>
    public LapInfo? NextLap()
    {
        if (_me.CompletedLaps == _laps || _sampledAt < _me.LapStartedAt)
        {
            return null;
        }

        _laps = _me.CompletedLaps;
        return Lap();
    }

    private static SessionInfo Describe(SimulationOptions options, RaceCar me, Guid sessionId, DateTimeOffset start) => new()
    {
        SessionId = sessionId,
        GameVersion = Version,
        Capabilities = RaceRoomGame.Capabilities,
        TrackName = "Simulated Circuit",
        LayoutName = "Grand Prix",
        LayoutLengthMeters = (float)Circuit.Instance.Length,
        // The game's own number, as the connector passes it on.
        SessionType = (SessionType)options.Session,
        StartedAtUtc = start,
        PlayerName = me.Name,
        SimDriverId = AccountOf(me),
        SimSlotId = me.Slot,
        CarName = me.Model.Name,
        CarClassName = me.Class.Name,
        SimCarId = me.Model.Id,
        SimCarClassId = me.Class.Id,
        Details = JsonSerializer.SerializeToElement(new RaceRoomSessionDetails
        {
            FuelUsageRate = 1,
            TyreWearRate = 1,
            SessionIteration = 1,
            SessionLengthFormat = 0,
            SessionTimeDurationSeconds = (float)(options.Minutes * 60),
            MaxIncidentPoints = CarTelemetry.IncidentPointsAllowed,
            ControlType = 0,
            Vehicle = new RaceRoomVehicleDetails { CarNumber = me.Slot + 1, SlotId = me.Slot, EngineType = me.Model.Battery is null ? 0 : 2 },
        }, JsonSerializerOptions.Web),
    };

    private LapInfo Lap() => new()
    {
        SessionId = Session.SessionId,
        LapNumber = _me.CompletedLaps,
        LapTime = _me.PreviousLap,
        IsValid = _me.PreviousLapCounts,
        Details = RaceRoomDetails.ToJson(new RaceRoomLapDetails((float)_telemetry.MostBurntInALap)),
    };

    public SessionStandings Standings()
    {
        var order = _race.Order(_me);
        var yellow = _race.Yellow;
        return new SessionStandings
        {
            SessionId = Session.SessionId,
            CapturedAtUtc = Now,
            SimulationTime = _options.Clock + _race.Time,
            SecondsRemaining = _race.SecondsLeft,
            LocalSimDriverId = AccountOf(_me),
            RaceLength = new RaceLength { DurationSeconds = _race.Seconds, Unit = RaceLengthUnit.Time },
            PitWindow = _race.PitWindowOf(_me),
            Sectors =
            [
                new TrackSector { Start = 0, Yellow = yellow[0] },
                new TrackSector { Start = (float)Circuit.SectorTwo, Yellow = yellow[1] },
                new TrackSector { Start = (float)Circuit.SectorThree, Yellow = yellow[2] },
            ],
            Drivers = [.. order.Select((car, place) => Standing(order, car, place))],
        };
    }

    private DriverStanding Standing(IReadOnlyList<RaceCar> order, RaceCar car, int place) => new()
    {
        SimDriverId = AccountOf(car),
        SlotId = car.Slot,
        DisplayName = car.Name,
        CarNumber = car.Slot + 1,
        SimCarId = car.Model.Id,
        SimCarClassId = car.Class.Id,
        Position = place + 1,
        PositionInClass = 1 + order.Take(place).Count(other => other.Class == car.Class),
        CompletedLaps = car.CompletedLaps,
        TrackPositionFraction = (float)car.Place,
        Sector = car.Sector,
        CurrentLapTime = TimeSpan.FromSeconds(_race.Time - car.LapStartedAt),
        PreviousLapTime = car.PreviousLap,
        BestLapTime = car.BestLap,
        CurrentLapValid = car.LapCounts,
        CurrentSectorTimes = [.. car.Splits],
        PreviousSectorTimes = [.. car.PreviousSplits],
        BestSectorTimes = [.. car.BestSplits],
        GapToCarAhead = place == 0 ? null : _race.Gap(order[place - 1], car),
        GapToCarBehind = place == order.Count - 1 ? null : _race.Gap(car, order[place + 1]),
        InPitLane = car.InPitLane,
        PitLaneState = car.PitLane,
        PitStopStatus = car.Stops > 0 ? PitStopStatus.Served : PitStopStatus.FourTyresUnserved,
        PitStopCount = car.Stops,
        PenaltyCount = car.Penalties,
        FinishStatus = car.Retired ? DriverFinishStatus.DidNotFinish
            : car.FinishedAt is not null ? DriverFinishStatus.Finished
            : DriverFinishStatus.None,
    };

    // Not a number, so it can never be somebody's real account.
    private static string AccountOf(RaceCar car) => $"simulated-{car.Slot + 1}";
}
