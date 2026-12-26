using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>One car in the race, moved in small steps.</summary>
internal sealed class RaceCar
{
    public required int Slot { get; init; }
    public required string Name { get; init; }
    public required CarClass Class { get; init; }
    public required CarModel Model { get; init; }
    public required Livery Livery { get; init; }

    /// <summary>What it could do.</summary>
    public required IdealLap Ideal { get; init; }

    public Circuit Circuit => Ideal.Circuit;

    public required DriverStyle Style { get; init; }

    /// <summary>The place of its box in the pit lane.</summary>
    public required double Box { get; init; }
    public required IReadOnlyList<PitStop> PitStops { get; init; }

    /// <summary>In practice and qualifying, where only the fastest lap counts.</summary>
    public required bool InRuns { get; init; }

    /// <summary>The lap that counts for nobody.</summary>
    public required int? InvalidLap { get; init; }

    /// <summary>What the driver makes of each corner, decided when it comes near.</summary>
    public required CornerPass[] Corners { get; init; }

    /// <summary>When it was at every place so far, to measure how far others are behind it.</summary>
    public Passings Passings { get; } = new();

    /// <summary>Metres driven since the line at the start. Negative on the grid.</summary>
    public double Distance { get; set; }
    public double Speed { get; set; }
    public double Acceleration { get; set; }

    /// <summary>The pedals, from 0 to 1.</summary>
    public double Throttle { get; set; }
    public double Brake { get; set; }

    /// <summary>The driver asks more of the tyres than they hold, with the brake and with the throttle.</summary>
    public bool Locks { get; set; }
    public bool SpinsWheels { get; set; }

    /// <summary>The share of the possible speed that the driver now goes for.</summary>
    public double Factor { get; set; }

    /// <summary>Where across the track it is going, and how far it is from the line now, in metres to the right.</summary>
    public Lane Lane { get; set; }
    public double Side { get; set; }

    /// <summary>Metres from the start of the lap, when everybody last looked around.</summary>
    public double LeadPlace { get; set; }

    /// <summary>The most speed that the others leave it.</summary>
    public double Allowed { get; set; } = double.PositiveInfinity;

    public RaceCar? Passes { get; set; }
    public RaceCar? PassedBy { get; set; }
    public double PassBegan { get; set; }

    /// <summary>It lifts to be passed, because the other one is faster or a lap ahead.</summary>
    public bool LetsBy { get; set; }
    public bool BlueFlag { get; set; }

    /// <summary>The braking zone in which it last thought about passing.</summary>
    public int TriedAt { get; set; } = -1;
    public bool SlowsForPits { get; set; }

    /// <summary>For how long the foot stays as it is, and how far down that is, from 0 to 1.</summary>
    public double PedalUntil { get; set; }
    public double PedalPlace { get; set; }
    public int Pulses { get; set; }

    /// <summary>The engine is let off the wheels until then, to shift down.</summary>
    public double ShiftsUntil { get; set; }

    /// <summary>1 is whole.</summary>
    public double Aerodynamics { get; set; } = 1;
    public double Suspension { get; set; } = 1;

    public int CompletedLaps { get; set; }
    public int LapsSinceStop { get; set; }

    /// <summary>Litres.</summary>
    public double Fuel { get; set; }

    /// <summary>Litres in the last step.</summary>
    public double Burnt { get; set; }

    /// <summary>How long it has stood in its last stop.</summary>
    public double Stood { get; set; }

    /// <summary>Counted when it leaves the pit lane.</summary>
    public int Stops { get; set; }

    /// <summary>Counted when it has its fuel and tyres.</summary>
    public int Serviced { get; set; }
    public int Penalties { get; set; }
    public PitLaneState PitLane { get; set; } = PitLaneState.OnTrack;

    /// <summary>It stands beside the track until this moment.</summary>
    public double? StandsUntil { get; set; }

    /// <summary>It retires after standing there.</summary>
    public bool StandsForGood { get; set; }
    public bool Retired { get; set; }

    /// <summary>When it crossed the line for the last time that counts.</summary>
    public double? FinishedAt { get; set; }

    /// <summary>It has left the track in this lap.</summary>
    public bool LapSpoiled { get; set; }

    /// <summary>How often it has left the track.</summary>
    public int Cuts { get; set; }
    public int Spins { get; set; }

    public double LapStartedAt { get; set; }
    public TimeSpan? PreviousLap { get; set; }
    public bool PreviousLapCounts { get; set; }
    public TimeSpan? BestLap { get; set; }
    public TimeSpan?[] Splits { get; set; } = [null, null, null];
    public TimeSpan?[] PreviousSplits { get; set; } = [null, null, null];
    public TimeSpan?[] BestSplits { get; set; } = [null, null, null];

    public bool InPitLane => PitLane is PitLaneState.Entering or PitLaneState.Stopped or PitLaneState.Exiting;

    public double Place => Distance / Circuit.Length - Math.Floor(Distance / Circuit.Length);

    /// <summary>Out of the pits at the start of a run, or back in at its end.</summary>
    public bool OutLap => InRuns && (LapsSinceStop == 0 || NextStop?.AfterLap == CompletedLaps);
    public bool InLap => InRuns && NextStop?.AfterLap == CompletedLaps + 1;

    /// <summary>The box at the start of a session is not one.</summary>
    public int StopsMade => InRuns ? Math.Max(0, Stops - 1) : Stops;

    public bool LapCounts => !LapSpoiled && !OutLap && !InLap && CompletedLaps + 1 != InvalidLap;

    /// <summary>0 is the first one after the line, also when that is in the next lap.</summary>
    public int NextCorner => Ideal.Apexes.Count(apex => apex < Place * Circuit.Length) % Ideal.Apexes.Count;

    /// <summary>After a spin, or for good.</summary>
    public bool Stands(double time) => Retired || StandsUntil > time;

    public PitStop? NextStop => Stops < PitStops.Count ? PitStops[Stops] : null;

    public int Sector => Place < Circuit.SectorTwo ? 1 : Place < Circuit.SectorThree ? 2 : 3;
}

/// <summary>One time through a corner.</summary>
internal record struct CornerPass(int Lap, CornerDrive Drive, bool Behind);

/// <summary>
/// A race of cars in up to three classes, driven in small steps as its plan says. The same plan always gives
/// the same race. It knows nothing about who reports it.
/// </summary>
internal sealed class Race
{
    /// <summary>Seconds.</summary>
    public const double Step = 0.01;

    private const double PitSpeed = 60 / 3.6;
    private const double YellowAfter = 4;

    // Metres before and after the slowest point of a corner.
    private const double CornerReach = 70;

    private readonly Circuit _circuit;
    private readonly double[] _yellowUntil = [-1, -1, -1];
    private readonly RacePlan _plan;
    private readonly List<Incident> _ahead;
    private readonly Traffic _traffic;
    private RaceCar[]? _order;
    private long _steps;

    public Race(RacePlan plan)
    {
        _plan = plan;
        _circuit = plan.Circuit;
        _ahead = [.. plan.Incidents.Where(incident => incident.Kind is not IncidentKind.LostConnection)];
        Cars =
        [
            .. plan.Entries.Select(entry => new RaceCar
            {
                Slot = entry.Car.Slot,
                Name = entry.Name,
                Class = entry.Car.Class,
                Model = entry.Car.Model,
                Livery = entry.Car.Livery,
                Ideal = _circuit.IdealLapOf(entry.Car.Model),
                Style = entry.Style,
                Box = _circuit.BoxOf(entry.Car.Slot, plan.Entries.Count),
                PitStops = entry.Strategy.Stops,
                Fuel = entry.Strategy.Fuel,
                InvalidLap = plan.InvalidLap,
                Corners = [.. _circuit.IdealLapOf(entry.Car.Model).Apexes.Select(_ => new CornerPass(int.MinValue, default, false))],
                // In front of the line, or in the box.
                Distance = plan.Kind is RaceRoomSession.Race ? -8 - entry.GridPlace * 8 : _circuit.BoxOf(entry.Car.Slot, plan.Entries.Count) * _circuit.Length,
                PitLane = plan.Kind is RaceRoomSession.Race ? PitLaneState.OnTrack : PitLaneState.Stopped,
                InRuns = plan.Kind is not RaceRoomSession.Race,
            }),
        ];
        _traffic = new Traffic(plan.Draw, _circuit, Cars);
        foreach (var car in Cars)
        {
            car.Passings.Add(car.Distance, 0);
        }
    }

    /// <summary>How long the race lasts, before the last lap is finished.</summary>
    public double Seconds => _plan.Seconds;

    public Draw Draw => _plan.Draw;

    public Circuit Circuit => _circuit;

    public RaceRoomSession Kind => _plan.Kind;

    private bool IsRace => Kind is RaceRoomSession.Race;

    public IReadOnlyList<RaceCar> Cars { get; }

    /// <summary>Seconds since the start.</summary>
    public double Time => _steps * Step;

    public double SecondsLeft => Math.Max(0, Seconds - Time);

    /// <summary>
    /// The leader has crossed the line after the time ran out, so every car now finishes its lap. Without a
    /// race it is when the time runs out.
    /// </summary>
    public bool Flagged { get; private set; }

    public bool Over => Cars.All(car => car.Retired || car.FinishedAt is not null);

    /// <summary>Open for about the middle third of the race. The game reports it for the driver's own car.</summary>
    public PitWindow PitWindowOf(RaceCar car)
    {
        if (!IsRace)
        {
            return new PitWindow { Status = PitWindowStatus.Unavailable };
        }

        var start = (int)(Seconds / 180);
        var end = (int)Math.Ceiling(Seconds / 90);
        return new PitWindow
        {
            Status = car.Stops > 0 ? PitWindowStatus.Completed
                : Time < start * 60 || Time >= end * 60 ? PitWindowStatus.Closed
                : car.PitLane is PitLaneState.Stopped ? PitWindowStatus.Stopped
                : PitWindowStatus.Open,
            Start = start,
            End = end,
            Unit = PitWindowUnit.Minutes,
        };
    }

    public IReadOnlyList<bool> Yellow => [.. _yellowUntil.Select(until => Time < until)];

    /// <summary>
    /// First to last, of those that are connected. A car that has finished keeps its place. Without a race the
    /// fastest lap decides.
    /// </summary>
    /// <param name="viewer">Always sees itself, also when nobody else does.</param>
    public IReadOnlyList<RaceCar> Order(RaceCar? viewer = null)
    {
        var order = Everyone();
        return Array.Exists(order, IsGone) ? Array.FindAll(order, car => car == viewer || !IsGone(car)) : order;
    }

    private RaceCar[] Everyone() => _order ??= !IsRace ? [.. Cars.OrderBy(car => car.BestLap ?? TimeSpan.MaxValue).ThenBy(car => car.Slot)] :
    [
        .. Cars.OrderByDescending(car => car.FinishedAt is null ? car.Distance : car.CompletedLaps * _circuit.Length)
            .ThenBy(car => car.FinishedAt ?? 0),
    ];

    /// <summary>Not connected for a moment, so it is missing from the timing.</summary>
    public bool IsGone(RaceCar car) => _plan.Incidents.Any(incident =>
        incident.Kind is IncidentKind.LostConnection && incident.Slot == car.Slot && Time >= incident.At && Time < incident.At + incident.Seconds);

    /// <summary>
    /// How long ago the car ahead was where the other one is now. After the finish, where it finished. Nothing
    /// when they don't race.
    /// </summary>
    public TimeSpan? Gap(RaceCar ahead, RaceCar behind)
    {
        if (!IsRace)
        {
            return null;
        }

        var (moment, place) = behind.FinishedAt is { } finished ? (finished, behind.CompletedLaps * _circuit.Length) : (Time, behind.Distance);
        return TimeSpan.FromSeconds(Math.Max(0, moment - ahead.Passings.At(place)));
    }

    public void Advance()
    {
        Incidents();
        if (!IsRace && !Flagged && Time >= Seconds)
        {
            Flagged = true;
            // Who is on the way in still crosses the line.
            foreach (var car in Cars.Where(car => car.InPitLane && car.CompletedLaps == car.NextStop?.AfterLap))
            {
                car.FinishedAt = Time;
            }
        }

        _traffic.Look(Time);
        foreach (var car in Cars)
        {
            Traffic.Steer(car);
            Move(car);
            _order = null;
        }

        _steps++;
        foreach (var car in Cars)
        {
            car.Passings.Add(car.Distance, Time);
            if (car.StandsUntil > Time && !car.Retired)
            {
                // It may still roll into the next sector.
                _yellowUntil[car.Sector - 1] = Time + YellowAfter;
            }
        }
    }

    private void Incidents()
    {
        // One that can't happen yet, because the car is in the pit lane, happens a little later.
        _ahead.RemoveAll(incident => Time >= incident.At && Happens(Cars[incident.Slot], incident));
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

        if (car.InPitLane || car.StandsUntil > Time || car.Passes is not null || !_traffic.CanLeaveTheTrack(car))
        {
            return false;
        }

        // It has to slow down first.
        car.StandsUntil = Time + incident.Seconds + car.Speed / 11;
        car.StandsForGood = incident.Kind is IncidentKind.Retirement;
        return true;
    }

    private void Move(RaceCar car)
    {
        car.Retired |= car.StandsForGood && car.StandsUntil < Time;
        if (car.Retired || car.StandsUntil > Time)
        {
            (car.Throttle, car.Brake, car.Locks, car.SpinsWheels) = (0, 1, car.Speed > 0, false);
            Roll(car, -Math.Min(car.Speed / Step, Left(car, 1)));
            return;
        }

        car.Factor = Math.Min(1, car.Style.Pace - Losses(car));
        // Not on the best line.
        car.Factor *= car.Lane is Lane.Edge || car.OutLap || car.InLap ? 0.92 : car.PassedBy is not null ? 0.95 : 1;

        FollowPitLane(car);
        if (car.InPitLane)
        {
            // At walking pace a limiter does it, so the pedals follow from the speed.
            var wish = (LaneSpeed(car) - car.Speed) / Step;
            var pull = Math.Min(0.6 * car.Model.EnginePull(car.Speed), wish);
            var at = Math.Max(-0.8 * car.Model.TyreHold(car.Speed), pull) + car.Model.Drag(car.Speed);
            car.Throttle = Towards(car.Throttle, Math.Clamp(at / car.Model.EnginePull(car.Speed), 0, 1), 12);
            car.Brake = Towards(car.Brake, car.Speed < 0.1 ? 1 : Math.Clamp(-at / car.Model.FullBrake, 0, 1), 12);
            (car.Locks, car.SpinsWheels) = (false, false);
            Roll(car, at - car.Model.Drag(car.Speed));
            return;
        }

        Press(car);
        var left = Left(car, 1);
        var drive = Time < car.ShiftsUntil ? 0 : car.Throttle * car.Model.EnginePull(car.Speed);
        var brake = car.Brake * car.Model.FullBrake;
        (car.Locks, car.SpinsWheels) = (brake > left + 0.1, drive > left + 0.1);
        // The engine slows the car down when nothing is pressed.
        var engine = car.Throttle < 0.02 ? 0.8 : 0;
        Roll(car, Math.Min(drive, left) - Math.Min(brake + engine, left) - car.Model.Drag(car.Speed));
    }

    /// <summary>What the tyres have left for speeding up and slowing down while turning.</summary>
    /// <param name="share">Of what they hold.</param>
    private double Left(RaceCar car, double share)
    {
        var hold = car.Model.TyreHold(car.Speed) * share;
        var side = car.Speed * car.Speed * _circuit.CurvatureAt(car.Distance);
        return Math.Sqrt(Math.Max(0, hold * hold - side * side));
    }

    /// <summary>
    /// The driver looks a little ahead and presses the pedal that brings the car to the speed that fits
    /// there. The feet need a moment to move, and the car does what the pedals say.
    /// </summary>
    private void Press(RaceCar car)
    {
        const double LooksAhead = 0.15;
        var wish = (WantedSpeed(car, car.Speed * LooksAhead) - car.Speed) / LooksAhead;
        var pull = car.Model.EnginePull(car.Speed);
        var needed = Math.Min(wish, Left(car, car.Factor * car.Factor)) + car.Model.Drag(car.Speed);
        // Somebody who does not get by in a few seconds is let by.
        if (car.LetsBy || car.PassedBy is not null && Time - car.PassBegan > 3)
        {
            needed = Math.Min(needed, 0.5 * pull);
        }

        // For a little the driver only lifts, and takes the brake where that is not enough. Behind somebody
        // else there is no corner to be slow enough for, so lifting does for longer.
        var lifting = car.Brake > 0 ? 0.8 : car.Allowed < car.Ideal.LimitAt(car.Distance + car.Speed * LooksAhead) * car.Factor ? 5 : 2;
        var brake = needed < -lifting ? Math.Min(1, -needed / car.Model.FullBrake) : 0;
        var throttle = brake > 0 ? 0 : Math.Clamp(needed / pull, 0, 1);
        if (Time >= car.PedalUntil)
        {
            var pulse = car.Pulses++;
            car.PedalUntil = Time + _plan.Draw.Between(0.04, 0.18, Purpose.PedalSeconds, car.Slot, pulse);
            car.PedalPlace = _plan.Draw.At(Purpose.Pedal, car.Slot, pulse);
        }

        // More and less than needed in turn, and on average just right.
        if (throttle is > 0.04 and < 0.96)
        {
            throttle += car.Style.Stabbing * (car.PedalPlace < throttle ? 1 - throttle : -throttle);
        }

        brake = Math.Min(1, brake * (1 + 0.8 * car.Style.Stabbing * (car.PedalPlace - 0.5)));
        if (brake > 0.1 && car.Model.GearAt(car.Speed) < car.Model.GearAt(car.Speed - car.Acceleration * Step))
        {
            car.ShiftsUntil = Time + 0.09;
        }

        if (Time < car.ShiftsUntil)
        {
            throttle = 0.7;
        }

        car.Throttle = Towards(car.Throttle, throttle, 60);
        car.Brake = Towards(car.Brake, brake, brake > car.Brake ? 14 : 7);
    }

    /// <param name="from">Where the pedal is.</param>
    /// <param name="to">Where it should be.</param>
    /// <param name="speed">How much of its way it can go in a second.</param>
    private static double Towards(double from, double to, double speed) =>
        from + Math.Clamp(to - from, -speed * Step, speed * Step);

    private void Roll(RaceCar car, double acceleration)
    {
        car.Acceleration = acceleration;
        // Below a millimetre per second it stands, or rounding would keep it rolling forever.
        var speed = car.Speed = car.Speed + acceleration * Step is > 0.001 and var next ? next : 0;
        var before = car.Distance;
        car.Distance += speed * Step;
        // A little also burns without throttle.
        car.Burnt = car.Retired ? 0
            : Math.Min(car.Fuel, Math.Max(0.03, car.Throttle) * car.Model.EnginePull(speed) * car.Model.Mass * Math.Max(speed, 20) / CarModel.JoulesPerLitre * Step);
        car.Fuel -= car.Burnt;
        if (speed > 0 && (before >= 0 || car.Distance >= 0))
        {
            if (Crossed(car, before, Circuit.SectorTwo))
            {
                car.Splits[0] = SinceLine(car, before, Circuit.SectorTwo);
            }

            if (Crossed(car, before, Circuit.SectorThree))
            {
                car.Splits[1] = SinceLine(car, before, Circuit.SectorThree);
            }

            if (Crossed(car, before, 0))
            {
                FinishLap(car, before);
            }
        }
    }

    private bool Crossed(RaceCar car, double before, double place) =>
        Math.Floor(car.Distance / _circuit.Length - place) > Math.Floor(before / _circuit.Length - place);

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
        // It did not begin at the line.
        var timed = !car.OutLap;
        car.Splits[2] = car.PreviousLap = timed ? TimeSpan.FromSeconds(at - car.LapStartedAt) : null;
        car.PreviousLapCounts = car.LapCounts;
        var counts = car.LapCounts;
        car.LapSpoiled = false;
        car.PreviousSplits = timed ? car.Splits : [null, null, null];
        car.Splits = [null, null, null];
        if (counts && (car.BestLap is null || car.PreviousLap < car.BestLap))
        {
            car.BestLap = car.PreviousLap;
            car.BestSplits = car.PreviousSplits;
        }

        car.LapStartedAt = at;
        car.CompletedLaps++;
        car.LapsSinceStop++;
        // The leader is the first of those still driving to complete this many laps.
        Flagged |= IsRace && at >= Seconds && Cars.All(other => other == car || other.Retired || other.CompletedLaps < car.CompletedLaps);
        // Without a race the time can also run out within a step.
        if (Flagged || !IsRace && at >= Seconds)
        {
            car.FinishedAt = at;
        }
    }

    /// <summary>What the driver wants to do some metres ahead.</summary>
    private double WantedSpeed(RaceCar car, double ahead)
    {
        var speed = car.Ideal.LimitAt(car.Distance + ahead) * car.Factor;
        if (car.FinishedAt is not null)
        {
            // Not in front of those who still race.
            return Math.Min(speed * (car.Side < -2 ? 0.7 : 0.95), car.Allowed);
        }

        var pits = car.PitLane is PitLaneState.Requested ? Stopping((_circuit.PitEntry - car.Place) * _circuit.Length - ahead, PitSpeed) : double.PositiveInfinity;
        car.SlowsForPits = car.PitLane is PitLaneState.Requested && (car.SlowsForPits || pits < Math.Min(speed, car.Speed + 5));
        return Math.Min(Math.Min(speed, pits), car.Allowed);
    }

    /// <summary>The lane goes from the end of one lap into the next.</summary>
    private void FollowPitLane(RaceCar car)
    {
        if (!IsRace && car.FinishedAt is not null && car.PitLane is PitLaneState.Stopped)
        {
            return;
        }

        var place = car.Place;
        var before = car.CompletedLaps == car.NextStop?.AfterLap - 1 && car.Distance > 0;
        var after = car.CompletedLaps == car.NextStop?.AfterLap;
        // Who is in the lane when the race ends still drives out of it.
        if (Flagged && !car.InPitLane || car.NextStop is not { } stop || !(before || after))
        {
            car.PitLane = PitLaneState.OnTrack;
        }
        else if (before)
        {
            car.Stood = 0;
            car.PitLane = place >= _circuit.PitEntry ? PitLaneState.Entering : place > 0.5 ? PitLaneState.Requested : PitLaneState.OnTrack;
        }
        else if (place >= _circuit.PitExit)
        {
            car.Stops++;
            car.LapsSinceStop = 0;
            car.PitLane = PitLaneState.OnTrack;
        }
        else if (car.PitLane is PitLaneState.Exiting)
        {
            return;
        }
        else if (car.Stood >= stop.Seconds)
        {
            if (car.Serviced == car.Stops)
            {
                car.Serviced++;
                car.Fuel = Math.Min(car.Model.Tank, car.Fuel + stop.Litres);
            }

            car.Stood += Step;
            // Not close to somebody who drives out just now.
            if (!Cars.Any(other => other.PitLane is PitLaneState.Exiting && (other.Place - car.Place) * _circuit.Length is > -45 and < 15))
            {
                car.PitLane = PitLaneState.Exiting;
            }
        }
        else if (place * _circuit.Length < car.Box * _circuit.Length - 0.2 || car.Speed > 0)
        {
            car.PitLane = PitLaneState.Entering;
        }
        else
        {
            car.PitLane = PitLaneState.Stopped;
            car.Stood += Step;
        }
    }

    private double LaneSpeed(RaceCar car) => car.PitLane switch
    {
        PitLaneState.Stopped => 0,
        PitLaneState.Entering when car.CompletedLaps == car.NextStop?.AfterLap =>
            (car.Box - car.Place) * _circuit.Length is > 0.2 and var metres ? Math.Min(PitSpeed, Math.Max(0.5, Stopping(metres, 0))) : 0,
        _ => PitSpeed,
    };

    /// <summary>The most speed from which the car can still slow down in time.</summary>
    private static double Stopping(double metres, double speed) =>
        Math.Sqrt(speed * speed + 2 * 8 * Math.Max(0, metres));

    /// <summary>
    /// What the driver leaves of the car's speed: for the corner, for tyres that get older, and for the
    /// weight of the fuel.
    /// </summary>
    private double Losses(RaceCar car)
    {
        var laps = car.LapsSinceStop;
        var loss = 0.05 * (2 - car.Aerodynamics - car.Suspension) + 0.0006 * laps + 0.00002 * laps * laps + 0.25 * car.Fuel * CarModel.KilogramsPerLitre / car.Model.Mass;
        for (var corner = 0; corner < car.Corners.Length; corner++)
        {
            var lap = (int)Math.Round((car.Distance - car.Ideal.Apexes[corner]) / _circuit.Length);
            var past = car.Distance - car.Ideal.Apexes[corner] - lap * _circuit.Length;
            if (Math.Abs(past) >= CornerReach)
            {
                continue;
            }

            ref var pass = ref car.Corners[corner];
            if (pass.Lap != lap)
            {
                pass = new CornerPass(lap, car.Style.Take(_plan.Draw, lap, corner, car.Corners.Length, laps), Behind: false);
            }

            if (past >= 0 && !pass.Behind)
            {
                pass.Behind = true;
                Suffer(car, pass.Drive);
            }

            loss += pass.Drive.Loss * Math.Pow(Math.Cos(past / CornerReach * Math.PI / 2), 2);
        }

        return loss;
    }

    /// <summary>What a mistake does besides costing speed.</summary>
    private void Suffer(RaceCar car, CornerDrive drive)
    {
        if (drive.Mistake is not (Mistake.Cut or Mistake.Spin) || car.InPitLane || car.FinishedAt is not null)
        {
            return;
        }

        car.LapSpoiled = true;
        car.Cuts++;
        // Kerbs and grass are rough.
        car.Suspension = Math.Max(0.5, car.Suspension - 0.05 * Math.Max(0, drive.Loss));
        // Nobody spins into the one next to them.
        if (drive.Mistake is Mistake.Spin && car.Passes is null && _traffic.CanLeaveTheTrack(car))
        {
            car.Spins++;
            car.StandsUntil = Time + drive.Seconds + car.Speed / 11;
            car.Aerodynamics = Math.Max(0.5, car.Aerodynamics - 0.012 * drive.Seconds);
        }
    }
}
