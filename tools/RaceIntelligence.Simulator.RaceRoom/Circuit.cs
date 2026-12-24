namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>Where a car is on the track, and how the track turns there.</summary>
/// <param name="X">Metres to the east.</param>
/// <param name="Y">Metres up.</param>
/// <param name="Z">Metres to the north.</param>
/// <param name="Heading">Radians clockwise from north.</param>
/// <param name="Curvature">One over the radius in metres. Positive turns right.</param>
/// <param name="Slope">Metres up per metre.</param>
internal readonly record struct TrackPoint(double X, double Y, double Z, double Heading, double Curvature, double Slope);

/// <summary>
/// A made-up circuit, and the fastest that a GT3 car gets around it: as fast as the tyres hold in the
/// corners, and accelerating and braking as hard as the car can between them.
/// </summary>
internal sealed class Circuit
{
    public const double Gravity = 9.81;
    public const double Mass = 1300;
    public const double SectorTwo = 0.34;
    public const double SectorThree = 0.68;

    private const double Grip = 1.45;
    private const double DownforceFactor = 1.6;
    private const double DragFactor = 0.62;
    private const double Power = 400_000;
    private const double TopSpeed = 74;

    // Where the straights would meet, and the radius of the corner that joins them. The line is the first
    // one, in the middle of a straight.
    private static readonly (double X, double Z, double Radius)[] Corners =
    [
        (0, 0, 0), (450, 0, 32), (500, 230, 55), (240, 160, 40), (215, 430, 48),
        (-70, 480, 95), (-130, 210, 19), (-330, 310, 60), (-430, 0, 36),
    ];

    private readonly TrackPoint[] _points;
    private readonly double[] _speeds;
    private readonly double[] _times;

    public static Circuit Instance { get; } = new();

    /// <summary>Metres.</summary>
    public double Length { get; }

    /// <summary>Where each corner is slowest, in metres from the line.</summary>
    public IReadOnlyList<double> Apexes { get; }

    /// <summary>Seconds, at racing speed.</summary>
    public double LapTime { get; }

    private Circuit()
    {
        _points = Trace(out var length);
        Length = length;
        _speeds = FastestSpeeds();
        _times = new double[_speeds.Length + 1];
        for (var i = 0; i < _speeds.Length; i++)
        {
            _times[i + 1] = _times[i] + Step * 2 / (_speeds[i] + _speeds[(i + 1) % _speeds.Length]);
        }

        LapTime = _times[^1];
        Apexes =
        [
            .. Enumerable.Range(0, _speeds.Length)
                .Where(i => _speeds[i] < TopSpeed * 0.9 && Enumerable.Range(1, 25).All(j =>
                    _speeds[i] < _speeds[Wrap(i - j)] && _speeds[i] <= _speeds[Wrap(i + j)]))
                .Select(i => i * Step),
        ];
    }

    private double Step => Length / _points.Length;

    public TrackPoint PointAt(double metres)
    {
        var (i, j, share) = Between(metres);
        var (a, b) = (_points[i], _points[j]);
        return new TrackPoint(
            Mix(a.X, b.X, share), Mix(a.Y, b.Y, share), Mix(a.Z, b.Z, share),
            a.Heading + Turn(a.Heading, b.Heading) * share,
            Mix(a.Curvature, b.Curvature, share), Mix(a.Slope, b.Slope, share));
    }

    /// <summary>The fastest speed here, in metres per second.</summary>
    public double SpeedAt(double metres)
    {
        var (i, j, share) = Between(metres);
        return Mix(_speeds[i], _speeds[j], share);
    }

    /// <summary>Seconds to here at racing speed, counting whole laps.</summary>
    public double TimeAt(double metres)
    {
        var (i, _, share) = Between(metres);
        return Math.Floor(metres / Length) * LapTime + Mix(_times[i], _times[i + 1], share);
    }

    public static double Downforce(double speed) => DownforceFactor * speed * speed;

    /// <summary>What air and rolling take away, in metres per second squared.</summary>
    public static double Drag(double speed) => 0.15 + DragFactor * speed * speed / Mass;

    /// <summary>What the engine can add, before drag.</summary>
    public static double EnginePull(double speed) => Math.Min(6.2, Power / (Mass * Math.Max(speed, 1)));

    /// <summary>What the tyres can take in any direction, in metres per second squared.</summary>
    public static double TyreHold(double speed) => Grip * (Gravity + Downforce(speed) / Mass);

    private int Wrap(int index) => (index % _points.Length + _points.Length) % _points.Length;

    private (int From, int To, double Share) Between(double metres)
    {
        var at = (metres / Length - Math.Floor(metres / Length)) * _points.Length;
        var from = Math.Min((int)at, _points.Length - 1);
        return (from, (from + 1) % _points.Length, at - from);
    }

    private static double Mix(double a, double b, double share) => a + (b - a) * share;

    private static double Turn(double from, double to) => Math.IEEERemainder(to - from, 2 * Math.PI);

    /// <summary>A smooth line through the corners, with a point for about every metre.</summary>
    private static TrackPoint[] Trace(out double length)
    {
        var fine = new List<(double X, double Z)>();
        for (var i = 0; i < Corners.Length; i++)
        {
            Round(Corners[(i + Corners.Length - 1) % Corners.Length], Corners[i], Corners[(i + 1) % Corners.Length], fine);
        }

        var along = new double[fine.Count + 1];
        for (var i = 0; i < fine.Count; i++)
        {
            var (a, b) = (fine[i], fine[(i + 1) % fine.Count]);
            along[i + 1] = along[i] + Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Z - a.Z, 2));
        }

        length = along[^1];
        var count = (int)length;
        var step1 = length / count;
        var line = new (double X, double Z)[count];
        for (int i = 0, at = 0; i < count; i++)
        {
            while (along[at + 1] < i * step1)
            {
                at++;
            }

            var share = (i * step1 - along[at]) / (along[at + 1] - along[at]);
            var (a, b) = (fine[at], fine[(at + 1) % fine.Count]);
            line[i] = (Mix(a.X, b.X, share), Mix(a.Z, b.Z, share));
        }

        var headings = Enumerable.Range(0, count).Select(i =>
        {
            var (a, b) = (line[(i + count - 1) % count], line[(i + 1) % count]);
            return Math.Atan2(b.X - a.X, b.Z - a.Z);
        }).ToArray();
        // Averaged, because a driver turns the wheel gradually.
        const int Around = 14;
        var points = new TrackPoint[count];
        for (var i = 0; i < count; i++)
        {
            var curvature = Turn(headings[(i + count - Around) % count], headings[(i + Around) % count]) / (2 * Around * step1);
            var round = 2 * Math.PI * i / count;
            points[i] = new TrackPoint(
                line[i].X, 9 * Math.Sin(round) + 3 * Math.Sin(3 * round), line[i].Z, headings[i], curvature,
                (9 * Math.Cos(round) + 9 * Math.Cos(3 * round)) * 2 * Math.PI / length);
        }

        return points;
    }

    /// <summary>Adds an arc that touches both straights. The straights themselves are only the gaps between arcs.</summary>
    private static void Round(
        (double X, double Z, double Radius) from, (double X, double Z, double Radius) corner,
        (double X, double Z, double Radius) to, List<(double X, double Z)> line)
    {
        var arrive = Math.Atan2(corner.X - from.X, corner.Z - from.Z);
        var turn = Turn(arrive, Math.Atan2(to.X - corner.X, to.Z - corner.Z));
        var back = corner.Radius * Math.Tan(Math.Abs(turn) / 2);
        var (x, z) = (corner.X - back * Math.Sin(arrive), corner.Z - back * Math.Cos(arrive));
        line.Add((x, z));
        var steps = (int)(corner.Radius * Math.Abs(turn) * 4);
        for (var i = 0; i < steps; i++)
        {
            var heading = arrive + turn * (i + 0.5) / steps;
            var stride = 2 * corner.Radius * Math.Sin(Math.Abs(turn) / steps / 2);
            x += stride * Math.Sin(heading);
            z += stride * Math.Cos(heading);
            line.Add((x, z));
        }
    }

    private double[] FastestSpeeds()
    {
        var speeds = _points.Select(point =>
        {
            // The tyres hold more as downforce grows with speed, so solve for it.
            var spare = Math.Abs(point.Curvature) - Grip * DownforceFactor / Mass;
            return spare <= 0 ? TopSpeed : Math.Min(TopSpeed, Math.Sqrt(Grip * Gravity / spare));
        }).ToArray();

        // Twice around, so that the end of the lap fits its beginning.
        for (var i = 0; i < speeds.Length * 2; i++)
        {
            var (from, to) = (i % speeds.Length, (i + 1) % speeds.Length);
            var pull = Math.Min(EnginePull(speeds[from]), Left(speeds[from], from)) - Drag(speeds[from]);
            speeds[to] = Math.Min(speeds[to], Math.Sqrt(speeds[from] * speeds[from] + 2 * Math.Max(0, pull) * Step));
        }

        for (var i = speeds.Length * 2; i > 0; i--)
        {
            var (from, to) = (i % speeds.Length, (i - 1) % speeds.Length);
            var brake = 0.9 * Left(speeds[from], from) + Drag(speeds[from]);
            speeds[to] = Math.Min(speeds[to], Math.Sqrt(speeds[from] * speeds[from] + 2 * brake * Step));
        }

        return speeds;

        // What the tyres have left for speeding up and slowing down while turning.
        double Left(double speed, int at)
        {
            var (hold, side) = (TyreHold(speed), speed * speed * _points[at].Curvature);
            return Math.Sqrt(Math.Max(0, hold * hold - side * side));
        }
    }
}
