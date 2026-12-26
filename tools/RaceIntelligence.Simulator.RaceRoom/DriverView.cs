using System.Globalization;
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
    private readonly IReadOnlySet<int> _computers;
    private bool _windowsReported;
    private int _laps;
    private double _sampledAt = -1;

    public DriverView(SimulationOptions simulation, Race of, int slot, Guid recordingId, DateTimeOffset start)
    {
        _options = simulation;
        _race = of;
        _me = of.Cars[slot];
        _telemetry = new CarTelemetry(of, _me);
        _times = new SampleTimes(of.Draw, slot);
        _computers = simulation.Computers;
        Session = Describe(of, _me, recordingId, start, simulation.Server);
    }

    public static GameVersionIdentity Version { get; } = new()
    {
        Game = RaceRoomGame.Identity,
        ApiVersionMajor = 3,
        ApiVersionMinor = 5,
        ConnectorVersion = GameVersionIdentity.SimulatorConnector,
    };

    public SessionInfo Session { get; }

    /// <summary>How long after a round moment this driver's collector looks at the timing, as a share of the time in between.</summary>
    public double Moment => _race.Draw.At(Purpose.Moment, _me.Slot);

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
            Session.RecordingId, Session.StartedAtUtc + TimeSpan.FromSeconds(time), _options.Clock + time, Math.Max(0, _race.Time - time)), windows)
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

    private static SessionInfo Describe(Race race, RaceCar me, Guid recordingId, DateTimeOffset start, int server) => new()
    {
        RecordingId = recordingId,
        GameVersion = Version,
        TrackName = me.Circuit.TrackName,
        LayoutName = me.Circuit.LayoutName,
        SimTrackId = Text(me.Circuit.TrackId),
        SimLayoutId = Text(me.Circuit.LayoutId),
        LayoutLengthMeters = (float)me.Circuit.Length,
        // The game's own number, as the connector passes it on.
        SessionType = (SessionType)race.Kind,
        SessionTypeName = race.Kind.ToString(),
        SessionIteration = 1,
        StartedAtUtc = start,
        PlayerName = me.Name,
        SimDriverId = AccountOf(me, server),
        SimCarId = Text(me.Model.Id),
        SimCarClassId = Text(me.Class.Id),
        SimLiveryId = Text(me.Livery.Id),
        Details = JsonSerializer.SerializeToElement(new RaceRoomSessionDetails
        {
            FuelUsageRate = 1,
            TyreWearRate = 1,
            SessionLengthFormat = 0,
            SessionTimeDurationSeconds = (float)race.Seconds,
            MaxIncidentPoints = CarTelemetry.IncidentPointsAllowed,
            ControlType = 0,
            Vehicle = new RaceRoomVehicleDetails
            {
                CarNumber = me.Livery.Number,
                ClassId = me.Class.Id,
                ModelId = me.Model.Id,
                LiveryId = me.Livery.Id,
                SlotId = me.Slot,
                EngineType = me.Model.Battery is null ? 0 : 2,
            },
        }, JsonSerializerOptions.Web),
    };

    private LapInfo Lap() => new()
    {
        RecordingId = Session.RecordingId,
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
            RecordingId = Session.RecordingId,
            CapturedAtUtc = Now,
            SimulationTime = _options.Clock + _race.Time,
            SecondsRemaining = _race.SecondsLeft,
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
        // A computer driver has no account, so it gets the id that the connector would give it.
        SimDriverId = IsComputer(car) ? RaceRoomComputerDriver.IdOf(car.Name, car.Livery.Id) : AccountOf(car, _options.Server),
        IsComputer = IsComputer(car),
        DisplayName = car.Name,
        CarNumber = car.Livery.Number,
        SimCarId = Text(car.Model.Id),
        SimCarClassId = Text(car.Class.Id),
        SimLiveryId = Text(car.Livery.Id),
        Position = place + 1,
        PositionInClass = 1 + order.Take(place).Count(other => other.Class == car.Class),
        CompletedLaps = car.CompletedLaps,
        TrackPositionFraction = (float)PlaceOf(car),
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
        PitStopStatus = car.StopsMade > 0 ? PitStopStatus.Served : PitStopStatus.FourTyresUnserved,
        PitStopCount = car.StopsMade,
        PenaltyCount = car.Penalties,
        FinishStatus = car.Retired ? DriverFinishStatus.DidNotFinish
            : car.FinishedAt is not null ? DriverFinishStatus.Finished
            : DriverFinishStatus.None,
    };

    /// <summary>
    /// Where this driver's game shows a car. The others come over the network, so they are a little behind, and every
    /// game has them in another place.
    /// </summary>
    private double PlaceOf(RaceCar car)
    {
        var delay = car == _me ? 0 : _race.Draw.Between(0.05, 0.3, Purpose.Delay, _me.Slot, car.Slot);
        // Not back over the line, as the lap is already counted.
        return Math.Max(0, car.Place - delay * car.Speed / _race.Circuit.Length);
    }

    private static string Text(int id) => id.ToString(CultureInfo.InvariantCulture);

    private bool IsComputer(RaceCar car) => car != _me && _computers.Contains(car.Slot);

    // Not a number, so it can never be somebody's real account.
    private static string AccountOf(RaceCar car, int server) => server == 1 ? $"simulated-{car.Slot + 1}" : $"simulated-{server}-{car.Slot + 1}";
}
