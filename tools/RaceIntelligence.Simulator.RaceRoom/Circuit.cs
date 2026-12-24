using System.Collections.Concurrent;

namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>Where a car is on the track, and how the track turns there.</summary>
/// <param name="X">Metres to the east.</param>
/// <param name="Y">Metres up.</param>
/// <param name="Z">Metres to the north.</param>
/// <param name="Heading">Radians clockwise from north.</param>
/// <param name="Curvature">One over the radius in metres. Positive turns right.</param>
/// <param name="Slope">Metres up per metre.</param>
internal readonly record struct TrackPoint(double X, double Y, double Z, double Heading, double Curvature, double Slope);

/// <summary>A made-up circuit. There are three, and none of them is like a real one.</summary>
internal sealed class Circuit
{
    public const double SectorTwo = 0.34;
    public const double SectorThree = 0.68;

    // Metres from the line.
    private const double PitLaneBefore = 127;
    private const double PitLaneAfter = 127;
    private const double FirstBox = 12;
    private const double LastBox = 112;


    private readonly TrackPoint[] _points;
    private readonly ConcurrentDictionary<CarModel, IdealLap> _laps = [];

    /// <param name="name">What it is chosen by.</param>
    /// <param name="corners">
    /// Where the straights would meet, and the radius of the corner that joins them. The line is the first
    /// one, in the middle of a straight.
    /// </param>
    private Circuit(string name, params (double X, double Z, double Radius)[] corners)
    {
        Name = name;
        _points = Trace(corners, out var length);
        Length = length;
    }

    public static IReadOnlyList<Circuit> All { get; } =
    [
        // Short, with slow corners.
        new("Circuit",
            (0, 0, 0), (450, 0, 32), (500, 230, 55), (240, 160, 40), (215, 430, 48),
            (-70, 480, 95), (-130, 210, 19), (-330, 310, 60), (-430, 0, 36)),

        // One corner flows into the next.
        new("Valley",
            (0, 0, 0), (430, 0, 70), (540, 260, 90), (370, 430, 60), (560, 650, 110), (420, 910, 80), (120, 830, 120),
            (60, 560, 70), (-180, 620, 90), (-330, 900, 60), (-620, 760, 100), (-560, 420, 130), (-680, 180, 70), (-430, 0, 80)),

        // Long straights and fast corners, with a few slow ones between them.
        new("Forest",
            (0, 0, 0), (750, 0, 45), (850, 330, 160), (740, 620, 30), (860, 860, 40), (930, 1300, 200), (560, 1560, 120),
            (100, 1480, 60), (-180, 1120, 220), (-130, 780, 35), (-420, 640, 50), (-760, 780, 180), (-930, 350, 90), (-760, 0, 40)),
    ];

    /// <summary>The first one, for when nobody chooses.</summary>
    public static Circuit Usual => All[0];

    public string Name { get; }

    public string TrackName => $"Simulated {Name}";

    /// <summary>Metres.</summary>
    public double Length { get; }

    /// <summary>The pit lane begins before the line and ends after it. These are shares of a lap.</summary>
    public double PitEntry => 1 - PitLaneBefore / Length;
    public double PitExit => PitLaneAfter / Length;

    /// <summary>Where a car stands in the pit lane, as a share of a lap. Each has its own box.</summary>
    public double BoxOf(int slot, int cars) => (FirstBox + (LastBox - FirstBox) * slot / Math.Max(1, cars - 1)) / Length;

    public static Circuit? Find(string name) => All.FirstOrDefault(circuit => circuit.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>About one for every metre.</summary>
    public IReadOnlyList<TrackPoint> Points => _points;

    /// <summary>Metres between two points.</summary>
    public double Step => Length / _points.Length;

    public IdealLap IdealLapOf(CarModel model) => _laps.GetOrAdd(model, car => new IdealLap(this, car));

    public TrackPoint PointAt(double metres)
    {
        var (i, j, share) = Between(metres);
        var (a, b) = (_points[i], _points[j]);
        return new TrackPoint(
            Mix(a.X, b.X, share), Mix(a.Y, b.Y, share), Mix(a.Z, b.Z, share),
            a.Heading + Turn(a.Heading, b.Heading) * share,
            Mix(a.Curvature, b.Curvature, share), Mix(a.Slope, b.Slope, share));
    }

    public double CurvatureAt(double metres)
    {
        var (i, j, share) = Between(metres);
        return Mix(_points[i].Curvature, _points[j].Curvature, share);
    }

    /// <summary>The points before and after a place, and how far it is between them.</summary>
    public (int From, int To, double Share) Between(double metres)
    {
        var at = (metres / Length - Math.Floor(metres / Length)) * _points.Length;
        var from = Math.Min((int)at, _points.Length - 1);
        return (from, (from + 1) % _points.Length, at - from);
    }

    private static double Mix(double a, double b, double share) => a + (b - a) * share;

    private static double Turn(double from, double to) => Math.IEEERemainder(to - from, 2 * Math.PI);

    /// <summary>A smooth line through the corners, with a point for about every metre.</summary>
    private static TrackPoint[] Trace((double X, double Z, double Radius)[] corners, out double length)
    {
        var fine = new List<(double X, double Z)>();
        for (var i = 0; i < corners.Length; i++)
        {
            Round(corners[(i + corners.Length - 1) % corners.Length], corners[i], corners[(i + 1) % corners.Length], fine);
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
}
