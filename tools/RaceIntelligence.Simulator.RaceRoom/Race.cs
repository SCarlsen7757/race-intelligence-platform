using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>One car in the race, moved in small steps.</summary>
internal sealed class RaceCar
{
    public required int Slot { get; init; }
    public required string Name { get; init; }
    public required string ClassId { get; init; }

    /// <summary>1 is as fast as the car can go.</summary>
    public required double Pace { get; init; }
    public required int StopAfterLap { get; init; }

    /// <summary>Seconds that it stands still in its stop.</summary>
    public required double StopSeconds { get; init; }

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
    public bool Retired { get; set; }

    /// <summary>When it crossed the line for the last time that counts.</summary>
    public double? FinishedAt { get; set; }

    public double LapStartedAt { get; set; }
    public TimeSpan? PreviousLap { get; set; }
    public TimeSpan? BestLap { get; set; }
    public TimeSpan?[] Splits { get; set; } = [null, null, null];
    public TimeSpan?[] PreviousSplits { get; set; } = [null, null, null];
    public TimeSpan?[] BestSplits { get; set; } = [null, null, null];

    public bool InPitLane => PitLane is PitLaneState.Entering or PitLaneState.Stopped or PitLaneState.Exiting;

    public double Place => Distance / Circuit.Instance.Length - Math.Floor(Distance / Circuit.Instance.Length);

    /// <summary>One lap does not count, for the screens that must leave it out.</summary>
    public bool LapCounts => CompletedLaps + 1 != Race.InvalidLap;

    public int Sector => Place < Circuit.SectorTwo ? 1 : Place < Circuit.SectorThree ? 2 : 3;
}

/// <summary>
/// A race of 30 cars in two classes, with everything that a screen has to cope with: a grid, stops,
/// spins with a yellow sector, a retirement, a lost connection, a penalty, lapped cars and a finish.
/// The same time always gives the same race.
/// </summary>
internal sealed class Race
{
    /// <summary>Seconds, the step of the game.</summary>
    public const double Step = 1 / 60.0;
    public const string FastClass = "1703";
    public const string SlowClass = "253";
    public const int InvalidLap = 3;

    private const double PitEntry = 0.95;
    private const double PitExit = 0.05;
    private const double PitBox = 0.02;
    private const double PitSpeed = 60 / 3.6;
    private const double YellowAfter = 4;

    private static readonly string[] FirstNames = ["Ada", "Ben", "Cleo", "Dan", "Eva", "Finn", "Gina", "Hugo", "Ida", "Jon"];
    private static readonly string[] LastNames =
    [
        "Ashford", "Berg", "Castellanos", "Dietrich", "Eriksen", "Fontaine", "Garcia", "Hoffmann", "Ivanov", "Jansen",
        "Keller", "Lindqvist", "Moreau", "Nakamura", "Olsen", "Petrov", "Quist", "Rossi", "Schmidt", "Tanaka",
        "Ulrich", "Virtanen", "Weber", "Xavier", "Yilmaz", "Zimmermann", "Bianchi", "Smith", "Smits", "van der Berg",
    ];

    /// <summary>The driver whose name says that the race is simulated.</summary>
    public const int SimulatedSlot = 11;

    private readonly Circuit _circuit = Circuit.Instance;
    private readonly double[] _yellowUntil = [-1, -1, -1];
    private readonly int _lost;
    private long _steps;

    /// <param name="seconds">How long the race lasts.</param>
    /// <param name="driver">The slot of the car that sends its telemetry. It never loses its connection.</param>
    public Race(double seconds, int driver = SimulatedSlot)
    {
        Seconds = seconds;
        _lost = driver == 8 ? 9 : 8;
        ExpectedLaps = Math.Max(2, (int)(seconds / _circuit.LapTime) + 1);
        Cars =
        [
            .. Enumerable.Range(0, 30).Select(slot => new RaceCar
            {
                Slot = slot,
                Name = slot == SimulatedSlot ? "Simulated" : $"{FirstNames[slot % 10]} {LastNames[slot]}",
                ClassId = slot < 19 ? FastClass : SlowClass,
                Pace = slot < 19 ? 0.985 - slot * 0.0014 : 0.915 - (slot - 19) * 0.002,
                StopAfterLap = Math.Clamp((int)Math.Round(ExpectedLaps * (0.35 + slot * 7 % 10 * 0.03)), 1, Math.Max(1, ExpectedLaps - 1)),
                StopSeconds = 7 + slot % 5,
                Distance = -8 - slot * 8,
            }),
        ];
    }

    /// <summary>How long the race lasts, before the last lap is finished.</summary>
    public double Seconds { get; }

    public int ExpectedLaps { get; }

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
    public List<RaceCar> Order() =>
    [
        .. Cars.Where(car => !IsGone(car)).OrderByDescending(car => car.FinishedAt is null ? car.Distance : car.CompletedLaps * _circuit.Length)
            .ThenBy(car => car.FinishedAt ?? 0),
    ];

    /// <summary>Not connected for a moment, so it is missing from the timing.</summary>
    public bool IsGone(RaceCar car) => car.Slot == _lost && Between(0.6, 25);

    public void Advance()
    {
        Incidents();
        foreach (var car in Cars)
        {
            Move(car);
        }

        _steps++;
    }

    private bool Between(double share, double seconds) => Time >= share * Seconds && Time < share * Seconds + seconds;

    private void Incidents()
    {
        Spin(Cars[17], 0.25, 6);
        Spin(Cars[5], 0.72, 4);
        Spin(Cars[25], 0.45, 14);
        Cars[25].Retired |= Cars[25].StandsUntil < Time;
        if (Between(0.5, Step))
        {
            Cars[4].Penalties = 1;
        }

        foreach (var car in Cars)
        {
            if (car.StandsUntil > Time && !car.Retired)
            {
                _yellowUntil[car.Sector - 1] = car.StandsUntil.Value + YellowAfter;
            }
        }
    }

    private void Spin(RaceCar car, double share, double seconds)
    {
        if (car.StandsUntil is null && Time >= share * Seconds && !car.InPitLane && car.FinishedAt is null)
        {
            car.StandsUntil = Time + seconds;
        }
    }

    private void Move(RaceCar car)
    {
        if (car.Retired || car.StandsUntil > Time)
        {
            car.Acceleration = -car.Speed / Step;
            car.Speed = 0;
            return;
        }

        var target = TargetSpeed(car);
        var speed = Math.Min(target, car.Speed + (Circuit.EnginePull(car.Speed) - Circuit.Drag(car.Speed)) * Step);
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
        Flagged |= at >= Seconds && Order()[0] == car;
        if (Flagged)
        {
            car.FinishedAt = at;
        }
    }

    private double TargetSpeed(RaceCar car)
    {
        var lap = (int)Math.Floor(car.Distance / _circuit.Length);
        var place = car.Place * _circuit.Length;
        var speed = _circuit.SpeedAt(place) * car.Pace * Form(car, lap, place);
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
        for (var corner = 0; corner < _circuit.Apexes.Count; corner++)
        {
            var away = Math.Abs(Math.IEEERemainder(place - _circuit.Apexes[corner], _circuit.Length));
            if (away < 70)
            {
                var chance = Chance(car.Slot, lap, corner);
                var loss = Math.Pow(chance, 6) * 0.12 + (corner == car.Slot % _circuit.Apexes.Count ? 0.03 : 0);
                form -= loss * Math.Pow(Math.Cos(away / 70 * Math.PI / 2), 2);
            }
        }

        return form;
    }

    /// <summary>From 0 to 1, always the same for the same car, lap and corner.</summary>
    private static double Chance(int car, int lap, int corner)
    {
        var mixed = unchecked((uint)(car * 73_856_093 ^ (lap + 1) * 19_349_663 ^ (corner + 1) * 83_492_791));
        mixed = unchecked((mixed ^ mixed >> 15) * 2_246_822_519u);
        mixed = unchecked((mixed ^ mixed >> 13) * 3_266_489_917u);
        return (mixed ^ mixed >> 16) / (double)uint.MaxValue;
    }
}
