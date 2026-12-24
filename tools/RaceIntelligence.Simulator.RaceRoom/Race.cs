using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>One car in the race, moved in small steps.</summary>
internal sealed class RaceCar
{
    public required int Slot { get; init; }
    public required string Name { get; init; }
    public required CarClass Class { get; init; }
    public required CarModel Model { get; init; }

    /// <summary>What it could do.</summary>
    public required IdealLap Ideal { get; init; }

    /// <summary>1 is as fast as the car can go.</summary>
    public required double Pace { get; init; }
    public required int StopAfterLap { get; init; }

    /// <summary>Seconds that it stands still in its stop.</summary>
    public required double StopSeconds { get; init; }

    public required Func<int, bool> IsInvalid { get; init; }

    /// <summary>When it was at every place so far, to measure how far others are behind it.</summary>
    public Passings Passings { get; } = new();

    /// <summary>Metres driven since the line at the start. Negative on the grid.</summary>
    public double Distance { get; set; }
    public double Speed { get; set; }
    public double Acceleration { get; set; }

    public int CompletedLaps { get; set; }
    public int LapsSinceStop { get; set; }
    public double Stood { get; set; }
    public int Stops { get; set; }
    public int Penalties { get; set; }
    public PitLaneState PitLane { get; set; } = PitLaneState.OnTrack;

    /// <summary>It stands beside the track until this moment.</summary>
    public double? StandsUntil { get; set; }

    /// <summary>It retires after standing there.</summary>
    public bool StandsForGood { get; set; }
    public bool Retired { get; set; }

    /// <summary>When it crossed the line for the last time that counts.</summary>
    public double? FinishedAt { get; set; }

    public double LapStartedAt { get; set; }
    public TimeSpan? PreviousLap { get; set; }
    public bool PreviousLapCounts { get; set; }
    public TimeSpan? BestLap { get; set; }
    public TimeSpan?[] Splits { get; set; } = [null, null, null];
    public TimeSpan?[] PreviousSplits { get; set; } = [null, null, null];
    public TimeSpan?[] BestSplits { get; set; } = [null, null, null];

    public bool InPitLane => PitLane is PitLaneState.Entering or PitLaneState.Stopped or PitLaneState.Exiting;

    public double Place => Distance / Circuit.Instance.Length - Math.Floor(Distance / Circuit.Instance.Length);

    public bool LapCounts => !IsInvalid(CompletedLaps + 1);

    public int Sector => Place < Circuit.SectorTwo ? 1 : Place < Circuit.SectorThree ? 2 : 3;
}

/// <summary>
/// A race of cars in up to three classes, driven in small steps as its plan says. The same plan always gives
/// the same race. It knows nothing about who reports it.
/// </summary>
internal sealed class Race
{
    /// <summary>Seconds, the step of the game.</summary>
    public const double Step = 1 / 60.0;

    private const double PitEntry = 0.95;
    private const double PitExit = 0.05;
    private const double PitBox = 0.02;
    private const double PitSpeed = 60 / 3.6;
    private const double YellowAfter = 4;

    private readonly Circuit _circuit = Circuit.Instance;
    private readonly double[] _yellowUntil = [-1, -1, -1];
    private readonly RacePlan _plan;
    private readonly List<Incident> _ahead;
    private RaceCar[]? _order;
    private long _steps;

    public Race(RacePlan plan)
    {
        _plan = plan;
        _ahead = [.. plan.Incidents.Where(incident => incident.Kind is not IncidentKind.LostConnection)];
        Cars =
        [
            .. plan.Entries.Select(entry => new RaceCar
            {
                Slot = entry.Car.Slot,
                Name = entry.Name,
                Class = entry.Car.Class,
                Model = entry.Car.Model,
                Ideal = _circuit.IdealLapOf(entry.Car.Model),
                Pace = entry.Pace,
                StopAfterLap = entry.StopAfterLap,
                StopSeconds = entry.StopSeconds,
                IsInvalid = lap => plan.IsInvalid(entry.Car.Slot, lap),
                Distance = -8 - entry.GridPlace * 8,
            }),
        ];
        foreach (var car in Cars)
        {
            car.Passings.Add(car.Distance, 0);
        }
    }

    /// <summary>How long the race lasts, before the last lap is finished.</summary>
    public double Seconds => _plan.Seconds;

    public int ExpectedLaps => _plan.ExpectedLaps;

    public IReadOnlyList<RaceCar> Cars { get; }

    /// <summary>Seconds since the start.</summary>
    public double Time => _steps * Step;

    public double SecondsLeft => Math.Max(0, Seconds - Time);

    /// <summary>The leader has crossed the line after the time ran out, so every car now finishes its lap.</summary>
    public bool Flagged { get; private set; }

    public bool Over => Flagged && Cars.All(car => car.Retired || car.FinishedAt is not null);

    /// <summary>Open for about the middle third of the race. The game reports it for the driver's own car.</summary>
    public PitWindow PitWindowOf(RaceCar car)
    {
        var start = (int)(Seconds / 180);
        var end = (int)Math.Ceiling(Seconds / 90);
        return new PitWindow
        {
            Status = car.PitLane is PitLaneState.Stopped ? PitWindowStatus.Stopped
                : car.Stops > 0 ? PitWindowStatus.Completed
                : Time >= start * 60 && Time < end * 60 ? PitWindowStatus.Open
                : PitWindowStatus.Closed,
            Start = start,
            End = end,
            Unit = PitWindowUnit.Minutes,
        };
    }

    public IReadOnlyList<bool> Yellow => [.. _yellowUntil.Select(until => Time < until)];

    /// <summary>First to last, of those that are connected. A car that has finished keeps its place.</summary>
    /// <param name="viewer">Always sees itself, also when nobody else does.</param>
    public IReadOnlyList<RaceCar> Order(RaceCar? viewer = null)
    {
        var order = Everyone();
        return Array.Exists(order, IsGone) ? Array.FindAll(order, car => car == viewer || !IsGone(car)) : order;
    }

    /// <summary>Also when it is not connected, because it still is in front.</summary>
    private RaceCar Leader() => Everyone()[0];

    private RaceCar[] Everyone() => _order ??=
    [
        .. Cars.OrderByDescending(car => car.FinishedAt is null ? car.Distance : car.CompletedLaps * _circuit.Length)
            .ThenBy(car => car.FinishedAt ?? 0),
    ];

    /// <summary>Not connected for a moment, so it is missing from the timing.</summary>
    public bool IsGone(RaceCar car) => _plan.Incidents.Any(incident =>
        incident.Kind is IncidentKind.LostConnection && incident.Slot == car.Slot && Time >= incident.At && Time < incident.At + incident.Seconds);

    /// <summary>How long ago the car ahead was where the other one is now. After the finish, where it finished.</summary>
    public TimeSpan Gap(RaceCar ahead, RaceCar behind)
    {
        var (moment, place) = behind.FinishedAt is { } finished ? (finished, behind.CompletedLaps * _circuit.Length) : (Time, behind.Distance);
        return TimeSpan.FromSeconds(Math.Max(0, moment - ahead.Passings.At(place)));
    }

    public void Advance()
    {
        Incidents();
        foreach (var car in Cars)
        {
            Move(car);
            _order = null;
        }

        _steps++;
        foreach (var car in Cars)
        {
            car.Passings.Add(car.Distance, Time);
        }
    }

    private void Incidents()
    {
        // One that can't happen yet, because the car is in the pit lane, happens a little later.
        _ahead.RemoveAll(incident => Time >= incident.At && Happens(Cars[incident.Slot], incident));

        foreach (var car in Cars)
        {
            if (car.StandsUntil > Time && !car.Retired)
            {
                _yellowUntil[car.Sector - 1] = car.StandsUntil.Value + YellowAfter;
            }
        }
    }

    private bool Happens(RaceCar car, Incident incident)
    {
        if (car.StandsForGood || car.FinishedAt is not null)
        {
            return true;
        }

        if (incident.Kind is IncidentKind.Penalty)
        {
            car.Penalties++;
            return true;
        }

        if (car.InPitLane || car.StandsUntil > Time)
        {
            return false;
        }

        car.StandsUntil = Time + incident.Seconds;
        car.StandsForGood = incident.Kind is IncidentKind.Retirement;
        return true;
    }

    private void Move(RaceCar car)
    {
        car.Retired |= car.StandsForGood && car.StandsUntil < Time;
        if (car.Retired || car.StandsUntil > Time)
        {
            car.Acceleration = -car.Speed / Step;
            car.Speed = 0;
            return;
        }

        var target = TargetSpeed(car);
        var speed = Math.Min(target, car.Speed + (car.Model.EnginePull(car.Speed) - car.Model.Drag(car.Speed)) * Step);
        car.Acceleration = (speed - car.Speed) / Step;
        car.Speed = speed;
        var before = car.Distance;
        car.Distance += speed * Step;
        if (before >= 0 || car.Distance >= 0)
        {
            Cross(car, before, Circuit.SectorTwo, () => car.Splits[0] = SinceLine(car, before, Circuit.SectorTwo));
            Cross(car, before, Circuit.SectorThree, () => car.Splits[1] = SinceLine(car, before, Circuit.SectorThree));
            Cross(car, before, 0, () => FinishLap(car, before));
        }
    }

    private void Cross(RaceCar car, double before, double place, Action crossed)
    {
        if (Math.Floor(car.Distance / _circuit.Length - place) > Math.Floor(before / _circuit.Length - place))
        {
            crossed();
        }
    }

    private TimeSpan SinceLine(RaceCar car, double before, double place) => TimeSpan.FromSeconds(MomentAt(car, before, place) - car.LapStartedAt);

    /// <summary>When the car was at that place, more exactly than a step.</summary>
    private double MomentAt(RaceCar car, double before, double place)
    {
        var at = (Math.Floor(car.Distance / _circuit.Length - place) + place) * _circuit.Length;
        return Time + Step * (at - before) / (car.Distance - before);
    }

    private void FinishLap(RaceCar car, double before)
    {
        if (before < 0 || car.FinishedAt is not null)
        {
            // From the grid over the line. The first lap is timed from the start.
            return;
        }

        var at = MomentAt(car, before, 0);
        car.Splits[2] = car.PreviousLap = TimeSpan.FromSeconds(at - car.LapStartedAt);
        car.PreviousLapCounts = car.LapCounts;
        car.PreviousSplits = car.Splits;
        car.Splits = [null, null, null];
        if (car.LapCounts && (car.BestLap is null || car.PreviousLap < car.BestLap))
        {
            car.BestLap = car.PreviousLap;
            car.BestSplits = car.PreviousSplits;
        }

        car.LapStartedAt = at;
        car.CompletedLaps++;
        car.LapsSinceStop++;
        Flagged |= at >= Seconds && Leader() == car;
        if (Flagged)
        {
            car.FinishedAt = at;
        }
    }

    private double TargetSpeed(RaceCar car)
    {
        var lap = (int)Math.Floor(car.Distance / _circuit.Length);
        var place = car.Place * _circuit.Length;
        var speed = car.Ideal.SpeedAt(place) * car.Pace * Form(car, lap, place);
        if (car.FinishedAt is not null)
        {
            return speed * 0.7;
        }

        // The lane goes from the end of one lap into the next.
        var entry = PitEntry * _circuit.Length;
        var stopping = car.Stops == 0 && (car.CompletedLaps == car.StopAfterLap - 1 || car.CompletedLaps == car.StopAfterLap);
        var beforeLine = stopping && car.CompletedLaps == car.StopAfterLap - 1 && car.Distance > 0;
        var afterLine = stopping && car.CompletedLaps == car.StopAfterLap;
        if (Flagged || !(beforeLine || afterLine))
        {
            car.PitLane = PitLaneState.OnTrack;
            return speed;
        }

        if (beforeLine)
        {
            car.PitLane = place >= entry ? PitLaneState.Entering : place > 0.5 * _circuit.Length ? PitLaneState.Requested : PitLaneState.OnTrack;
            return Math.Min(speed, Stopping(entry - place, PitSpeed));
        }

        if (place >= PitExit * _circuit.Length)
        {
            car.Stops++;
            car.LapsSinceStop = 0;
            car.PitLane = PitLaneState.OnTrack;
            return speed;
        }

        var box = PitBox * _circuit.Length;
        if (car.Stood >= car.StopSeconds)
        {
            car.PitLane = PitLaneState.Exiting;
            return Math.Min(speed, PitSpeed);
        }

        if (place < box - 0.2)
        {
            car.PitLane = PitLaneState.Entering;
            return Math.Min(PitSpeed, Math.Max(0.5, Stopping(box - place, 0)));
        }

        car.PitLane = PitLaneState.Stopped;
        car.Stood += Step;
        return 0;
    }

    /// <summary>The most speed from which the car can still slow down in time.</summary>
    private static double Stopping(double metres, double speed) =>
        Math.Sqrt(speed * speed + 2 * 9 * Math.Max(0, metres));

    /// <summary>
    /// Nobody drives every lap the same. Tyres get older, and now and then a corner goes wrong. Everyone
    /// has one corner that always costs time, so that an analysis has something to find.
    /// </summary>
    private double Form(RaceCar car, int lap, double place)
    {
        var form = 1 - 0.0008 * car.LapsSinceStop;
        for (var corner = 0; corner < car.Ideal.Apexes.Count; corner++)
        {
            var away = Math.Abs(Math.IEEERemainder(place - car.Ideal.Apexes[corner], _circuit.Length));
            if (away < 70)
            {
                var chance = _plan.Draw.At(Purpose.Corner, car.Slot, lap, corner);
                var loss = Math.Pow(chance, 6) * 0.12 + (corner == car.Slot % car.Ideal.Apexes.Count ? 0.03 : 0);
                form -= loss * Math.Pow(Math.Cos(away / 70 * Math.PI / 2), 2);
            }
        }

        return form;
    }
}
