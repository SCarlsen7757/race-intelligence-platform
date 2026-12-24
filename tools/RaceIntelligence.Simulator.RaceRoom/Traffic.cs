namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>Where across the track a car is going.</summary>
internal enum Lane
{
    /// <summary>The fastest way around.</summary>
    Line,

    /// <summary>Next to it, to pass somebody.</summary>
    Beside,

    /// <summary>On the other side of it, out of the way: to and from the pits, after a spin and after the finish.</summary>
    Edge,

    /// <summary>Not on the track.</summary>
    Off,
}

/// <summary>
/// What the cars do because of each other: keep a distance, pass, let somebody by, and wait for a gap. It only
/// says how fast a car may go and where across the track it should be. The driver's feet do the rest.
/// </summary>
internal sealed class Traffic
{
    /// <summary>Metres from the middle of one car to the middle of the next when they touch.</summary>
    public const double CarLength = 4.8;

    // Metres. Cars this far apart sideways can be next to each other.
    private const double Apart = 2.2;
    private const double Smallest = CarLength + 2;
    private const double Reach = 250;

    private readonly Draw _draw;
    private readonly Circuit _circuit;
    private readonly double _length;
    private readonly RaceCar[] _all;
    private readonly List<RaceCar> _road = [];
    private readonly List<RaceCar> _leaving = [];

    public Traffic(Draw draw, Circuit circuit, IReadOnlyList<RaceCar> cars)
    {
        _draw = draw;
        _circuit = circuit;
        _length = circuit.Length;
        _all = [.. cars];
    }

    /// <summary>
    /// Everybody looks at where the others are now, before anybody moves. So it does not matter who moves first.
    /// </summary>
    public void Look(double time)
    {
        // Nearly in order already, because they were the last time.
        SortByPlace();
        _road.Clear();
        _leaving.Clear();
        foreach (var car in _all)
        {
            car.LeadPlace = car.Place * _length;
            (car.Allowed, car.BlueFlag) = (double.PositiveInfinity, false);
            if (car.InPitLane)
            {
                End(car);
                (car.Lane, car.Side) = (Lane.Edge, SideOf(Lane.Edge));
                if (car.PitLane is Core.Sessions.PitLaneState.Exiting)
                {
                    _leaving.Add(car);
                }
            }
            else if (!(car.Lane is Lane.Off && car.Side == SideOf(Lane.Off)) || !car.Stands(time))
            {
                _road.Add(car);
            }
        }

        foreach (var car in _road)
        {
            car.Lane = LaneFor(car, time);
        }

        for (var i = 0; i < _road.Count; i++)
        {
            Follow(i, time);
        }
    }

    /// <summary>Across the track, as far as a car gets in one step.</summary>
    public static void Steer(RaceCar car)
    {
        var most = (car.Lane is Lane.Off ? 8 : Math.Min(3, 0.2 * car.Speed)) * Race.Step;
        car.Side += Math.Clamp(SideOf(car.Lane) - car.Side, -most, most);
    }

    private static double SideOf(Lane lane) => lane switch
    {
        Lane.Beside => 3,
        Lane.Edge => -3,
        Lane.Off => -8,
        _ => 0,
    };

    private void SortByPlace()
    {
        for (var i = 1; i < _all.Length; i++)
        {
            var car = _all[i];
            var place = car.Place;
            var j = i - 1;
            for (; j >= 0 && _all[j].Place > place; j--)
            {
                _all[j + 1] = _all[j];
            }

            _all[j + 1] = car;
        }
    }

    private Lane LaneFor(RaceCar car, double time)
    {
        if (car.Stands(time))
        {
            End(car);
            return Lane.Off;
        }

        if (car.Passes is not null)
        {
            return Lane.Beside;
        }

        if (car.PassedBy is not null)
        {
            return Lane.Line;
        }

        if (car.Lane is Lane.Off && !HasRoom(car, Lane.Edge))
        {
            // It would have to cross the edge.
            car.Allowed = 0;
            return Lane.Off;
        }

        var aside = car.Lane is Lane.Edge or Lane.Off;
        return car.FinishedAt is not null || car.SlowsForPits
            ? aside || car.Side < 0.5 && HasRoom(car, Lane.Edge) ? Lane.Edge : Lane.Line
            : aside && !HasRoom(car, Lane.Line) ? Lane.Edge : Lane.Line;
    }

    /// <summary>Nobody is beside it, so it can leave the track.</summary>
    public bool CanLeaveTheTrack(RaceCar car) => _road.TrueForAll(other =>
        other == car || other.Lane is not Lane.Edge && Math.Abs(other.Side - car.Side) < Apart || Metres(car, other) is > 15 and var ahead && ahead < _length - 25);

    /// <summary>Nobody has to brake hard when it moves over there.</summary>
    private bool HasRoom(RaceCar car, Lane lane)
    {
        foreach (var other in _road)
        {
            if (other == car || other.Lane is Lane.Off || other.Lane is Lane.Edge != lane is Lane.Edge)
            {
                continue;
            }

            var ahead = Metres(car, other);
            var behind = _length - ahead;
            if (ahead < Smallest + 1 + Closing(car, other) || behind < Smallest + 1 + 0.15 * other.Speed + Closing(other, car))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The metres that the one behind needs to come down to the speed of the next.</summary>
    private static double Closing(RaceCar one, RaceCar next) => Math.Max(0, one.Speed * one.Speed - next.Speed * next.Speed) / (2 * 8);

    private void Follow(int index, double time)
    {
        var car = _road[index];
        if (car.PassedBy is { } passer)
        {
            GiveWay(car, passer, time);
        }

        if (car.Lane is Lane.Edge)
        {
            // That is where they come out of the pits.
            foreach (var other in _leaving)
            {
                Keep(car, other, Metres(car, other));
            }
        }

        for (var step = 1; step < _road.Count; step++)
        {
            var other = _road[(index + step) % _road.Count];
            var metres = Metres(car, other);
            if (metres > Reach)
            {
                return;
            }

            if (!Blocks(car, other))
            {
                continue;
            }

            Keep(car, other, metres);
            Try(car, other, metres, time);
            return;
        }
    }

    /// <summary>A safe distance, and never faster than it can still slow down from.</summary>
    private static void Keep(RaceCar car, RaceCar other, double metres)
    {
        var free = metres - Smallest;
        var keeping = other.Speed + (free - 0.3 * car.Speed) / 2;
        var stopping = Math.Sqrt(other.Speed * other.Speed + 2 * 9 * Math.Max(0, free));
        car.Allowed = Math.Max(0, Math.Min(car.Allowed, Math.Min(keeping, stopping)));
    }

    /// <summary>The car would drive into the other one, or into where it is going.</summary>
    private static bool Blocks(RaceCar car, RaceCar other)
    {
        if (car.PassedBy == other)
        {
            return false;
        }

        var apart = Math.Abs(car.Side - other.Side) >= Apart;
        if (other.Lane is Lane.Off && car.Lane is Lane.Edge)
        {
            // It slides across the edge.
            return other.Side > SideOf(Lane.Edge) - Apart;
        }

        if (car.Passes == other || other.Lane is Lane.Off || car.Lane is Lane.Off)
        {
            return !apart;
        }

        return !apart || car.Lane is Lane.Edge == other.Lane is Lane.Edge;
    }

    /// <summary>The driver behind decides whether to pass.</summary>
    private void Try(RaceCar car, RaceCar other, double metres, double time)
    {
        var seconds = (metres - CarLength) / Math.Max(5, car.Speed);
        if (seconds > 1.5 || time < 5 || !IsFree(car) || !IsFree(other))
        {
            return;
        }

        // How much of a lap time the one behind is faster, as they drive now.
        var quicker = car.Ideal.Seconds < 0.99 * other.Ideal.Seconds;
        var slower = other.Ideal.Seconds < 0.99 * car.Ideal.Seconds;
        var faster = 1 - car.Ideal.Seconds / car.Factor * other.Factor / other.Ideal.Seconds;
        var laps = car.InRuns ? other.OutLap || other.InLap : car.Distance - other.Distance > _length / 2;
        if (laps && !slower || (laps || quicker) && faster > -0.01)
        {
            other.BlueFlag = true;
            if (seconds < 0.7 && Math.Abs(_circuit.CurvatureAt(car.Distance + car.Speed)) < 0.012)
            {
                Begin(car, other, time);
            }

            return;
        }

        // Among equals it takes a braking zone, and each is one chance.
        var corner = car.CompletedLaps * 100 + car.NextCorner;
        if (seconds > 0.5 || other.Brake < 0.1 || car.TriedAt == corner)
        {
            return;
        }

        car.TriedAt = corner;
        if (_draw.At(Purpose.Pass, car.Slot, corner, other.Slot) < Math.Clamp(0.05 + 12 * faster, 0, 0.8))
        {
            Begin(car, other, time);
        }
    }

    private static bool IsFree(RaceCar car) =>
        car is { Lane: Lane.Line, Passes: null, PassedBy: null, FinishedAt: null, SlowsForPits: false } && Math.Abs(car.Side) < 0.5;

    private static void Begin(RaceCar car, RaceCar other, double time)
    {
        (car.Passes, other.PassedBy) = (other, car);
        (car.PassBegan, other.PassBegan) = (time, time);
        other.LetsBy = other.BlueFlag;
    }

    private static void End(RaceCar car)
    {
        if (car.Passes is { } passed)
        {
            (car.Passes, passed.PassedBy, passed.LetsBy) = (null, null, false);
        }

        if (car.PassedBy is { } passer)
        {
            (car.PassedBy, passer.Passes, car.LetsBy) = (null, null, false);
        }
    }

    /// <summary>A pass that has begun ends well, because the one in front leaves room until the other is clear.</summary>
    private void GiveWay(RaceCar car, RaceCar passer, double time)
    {
        var late = time - car.PassBegan > 10;
        var ahead = Metres(car, passer);
        if (ahead > _length / 2)
        {
            // Something held the other one up. It can go back behind this car.
            var behind = _length - ahead;
            if (behind > 60 || late && behind > Smallest + 1 + 0.15 * passer.Speed + Closing(passer, car))
            {
                End(car);
            }
            else if (late)
            {
                car.Allowed = 0.93 * passer.Speed;
            }

            return;
        }

        if (ahead >= Smallest)
        {
            End(car);
            return;
        }

        car.Allowed = 0.93 * passer.Speed;
    }

    /// <summary>From one car forward to the other.</summary>
    private double Metres(RaceCar from, RaceCar to)
    {
        var metres = to.LeadPlace - from.LeadPlace;
        return metres < 0 ? metres + _length : metres;
    }
}
