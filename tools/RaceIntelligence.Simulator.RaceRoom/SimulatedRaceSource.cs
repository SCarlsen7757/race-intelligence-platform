using System.Runtime.CompilerServices;
using System.Text.Json;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Connectors.RaceRoom;
using RaceIntelligence.Core.Capabilities;
using RaceIntelligence.Core.Games;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>Stands in for RaceRoom, and reports the simulated race as one of its drivers would see it.</summary>
internal sealed class SimulatedRaceSource(SimulationOptions options, TimeSpan standingsInterval, TimeProvider clock)
    : ITelemetrySource<RaceRoomReading>
{
    private const double SecondsAfterTheFinish = 5;

    public GameVersionIdentity? Version { get; } = new()
    {
        Game = RaceRoomGame.Identity,
        ApiVersionMajor = 3,
        ApiVersionMinor = 5,
        ConnectorVersion = "simulator",
    };

    public SimCapabilities Capabilities => Declared;

    // Only reading the game needs Windows, and nothing here does that.
#pragma warning disable CA1416
    public static SimCapabilities Declared => RaceRoomTelemetrySource.DeclaredCapabilities;
#pragma warning restore CA1416

    public ConnectionState State { get; private set; } = ConnectionState.Connected;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public async IAsyncEnumerable<TelemetryEvent<RaceRoomReading>> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var race = new Race(options.Minutes * 60, options.Driver - 1);
        var me = race.Cars[options.Driver - 1];
        var session = Describe(me);
        var telemetry = new CarTelemetry(race, me, session.SessionId);
        var start = session.StartedAtUtc;

        State = ConnectionState.InSession;
        yield return new ConnectionStateChanged { OccurredAtUtc = start, State = State };
        yield return new SessionStarted { OccurredAtUtc = start, Session = session };

        var laps = 0;
        var samples = 0;
        var nextStandings = 0.0;
        double? overAt = null;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(16), clock);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            var due = (clock.GetUtcNow() - start).TotalSeconds * options.Speed;
            while (race.Time < due)
            {
                race.Advance();
                telemetry.Advance();
                // The moment that it happens in the race, which runs ahead of the clock on the wall when it is sped up.
                var at = start + TimeSpan.FromSeconds(race.Time);
                yield return new TelemetrySampleReceived<RaceRoomReading>
                {
                    OccurredAtUtc = at,
                    Sample = new RaceRoomReading(
                        telemetry.ToSample(at, options.Clock + race.Time),
                        samples++ == 0 ? CarTelemetry.Windows : null)
                    {
                        Clock = new SessionClock((float)race.SecondsLeft, ExtraLap: false),
                    },
                };
                // After the first sample of the new lap, as the connector does it.
                if (me.CompletedLaps > laps)
                {
                    laps = me.CompletedLaps;
                    yield return new LapCompleted { OccurredAtUtc = at, Lap = Describe(me, session.SessionId) };
                }

                if (race.Time >= nextStandings)
                {
                    nextStandings += standingsInterval > TimeSpan.Zero ? standingsInterval.TotalSeconds : 0.1;
                    yield return new StandingsUpdated { OccurredAtUtc = at, Standings = Standings(race, me, session.SessionId, at) };
                }

                overAt ??= race.Over ? race.Time : null;
                if (race.Time > overAt + SecondsAfterTheFinish)
                {
                    State = ConnectionState.Connected;
                    yield return new SessionEnded { OccurredAtUtc = at, SessionId = session.SessionId };
                    yield return new ConnectionStateChanged { OccurredAtUtc = at, State = State, Reason = "the race is over" };
                    yield break;
                }
            }
        }
    }

    private SessionInfo Describe(RaceCar me) => new()
    {
        SessionId = Guid.CreateVersion7(),
        GameVersion = Version!,
        Capabilities = Capabilities,
        TrackName = "Simulated Circuit",
        LayoutName = "Grand Prix",
        LayoutLengthMeters = (float)Circuit.Instance.Length,
        // The game's own number, as the connector passes it on.
        SessionType = (SessionType)options.Session,
        StartedAtUtc = options.Start?.ToUniversalTime() ?? clock.GetUtcNow(),
        PlayerName = me.Name,
        SimDriverId = AccountOf(me),
        SimSlotId = me.Slot,
        CarName = me.ClassId == Race.FastClass ? "Simulated GT3" : "Simulated GT4",
        CarClassName = me.ClassId == Race.FastClass ? "GT3" : "GT4",
        SimCarId = CarOf(me),
        SimCarClassId = me.ClassId,
        Details = JsonSerializer.SerializeToElement(new RaceRoomSessionDetails
        {
            FuelUsageRate = 1,
            TyreWearRate = 1,
            SessionIteration = 1,
            SessionLengthFormat = 0,
            SessionTimeDurationSeconds = (float)(options.Minutes * 60),
            MaxIncidentPoints = CarTelemetry.IncidentPointsAllowed,
            ControlType = 0,
            Vehicle = new RaceRoomVehicleDetails { CarNumber = me.Slot + 1, SlotId = me.Slot, EngineType = 0 },
        }, JsonSerializerOptions.Web),
    };

    private static LapInfo Describe(RaceCar me, Guid sessionId) => new()
    {
        SessionId = sessionId,
        LapNumber = me.CompletedLaps,
        LapTime = me.PreviousLap,
        IsValid = me.CompletedLaps != Race.InvalidLap,
        Details = RaceRoomDetails.ToJson(new RaceRoomLapDetails((float)CarTelemetry.FuelPerLap)),
    };

    private SessionStandings Standings(Race race, RaceCar me, Guid sessionId, DateTimeOffset at)
    {
        var order = race.Order().ToArray();
        var yellow = race.Yellow;
        return new SessionStandings
        {
            SessionId = sessionId,
            CapturedAtUtc = at,
            SimulationTime = options.Clock + race.Time,
            SecondsRemaining = race.SecondsLeft,
            LocalSimDriverId = AccountOf(me),
            RaceLength = new RaceLength { DurationSeconds = race.Seconds, Unit = RaceLengthUnit.Time },
            PitWindow = race.PitWindowOf(me),
            Sectors =
            [
                new TrackSector { Start = 0, Yellow = yellow[0] },
                new TrackSector { Start = (float)Circuit.SectorTwo, Yellow = yellow[1] },
                new TrackSector { Start = (float)Circuit.SectorThree, Yellow = yellow[2] },
            ],
            Drivers = [.. order.Select((car, place) => Standing(race, order, car, place))],
        };
    }

    private static DriverStanding Standing(Race race, RaceCar[] order, RaceCar car, int place) => new()
    {
        SimDriverId = AccountOf(car),
        SlotId = car.Slot,
        DisplayName = car.Name,
        CarNumber = car.Slot + 1,
        SimCarId = CarOf(car),
        SimCarClassId = car.ClassId,
        Position = place + 1,
        PositionInClass = 1 + order.Take(place).Count(other => other.ClassId == car.ClassId),
        CompletedLaps = car.CompletedLaps,
        TrackPositionFraction = (float)car.Place,
        Sector = car.Sector,
        CurrentLapTime = TimeSpan.FromSeconds(race.Time - car.LapStartedAt),
        PreviousLapTime = car.PreviousLap,
        BestLapTime = car.BestLap,
        CurrentLapValid = car.LapCounts,
        CurrentSectorTimes = [.. car.Splits],
        PreviousSectorTimes = [.. car.PreviousSplits],
        BestSectorTimes = [.. car.BestSplits],
        GapToCarAhead = place == 0 ? null : Gap(order[place - 1], car),
        GapToCarBehind = place == order.Length - 1 ? null : Gap(car, order[place + 1]),
        InPitLane = car.InPitLane,
        PitLaneState = car.PitLane,
        PitStopStatus = car.Stops > 0 ? PitStopStatus.Served : PitStopStatus.FourTyresUnserved,
        PitStopCount = car.Stops,
        PenaltyCount = car.Penalties,
        FinishStatus = car.Retired ? DriverFinishStatus.DidNotFinish
            : car.FinishedAt is not null ? DriverFinishStatus.Finished
            : DriverFinishStatus.None,
    };

    private static TimeSpan Gap(RaceCar ahead, RaceCar behind) => ahead.FinishedAt is { } first && behind.FinishedAt is { } next
        ? TimeSpan.FromSeconds(Math.Max(0, next - first))
        : TimeSpan.FromSeconds(Math.Max(
            0, (Circuit.Instance.TimeAt(ahead.Distance) - Circuit.Instance.TimeAt(behind.Distance)) / behind.Pace));

    // Not a number, so it can never be somebody's real account.
    private static string AccountOf(RaceCar car) => $"simulated-{car.Slot + 1}";

    private static string CarOf(RaceCar car) => car.ClassId == Race.FastClass ? "simulated-gt3" : "simulated-gt4";
}
