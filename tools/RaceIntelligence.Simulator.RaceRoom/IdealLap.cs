namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// The fastest that a type of car gets around the circuit: as fast as the tyres hold in the corners, and
/// accelerating and braking as hard as the car can between them.
/// </summary>
internal sealed class IdealLap
{
    private readonly Circuit _circuit;
    private readonly CarModel _model;
    private readonly double[] _speeds;

    public IdealLap(Circuit circuit, CarModel model)
    {
        _circuit = circuit;
        _model = model;
        _speeds = FastestSpeeds();
        Seconds = Enumerable.Range(0, _speeds.Length).Sum(i => circuit.Step * 2 / (_speeds[i] + _speeds[(i + 1) % _speeds.Length]));
        Apexes =
        [
            .. Enumerable.Range(0, _speeds.Length)
                .Where(i => _speeds[i] < model.TopSpeed * 0.9 && Enumerable.Range(1, 25).All(j =>
                    _speeds[i] < _speeds[(i - j + _speeds.Length) % _speeds.Length] && _speeds[i] <= _speeds[(i + j) % _speeds.Length]))
                .Select(i => i * circuit.Step),
        ];
    }

    public double Seconds { get; }

    /// <summary>With the throttle open for two thirds of the lap.</summary>
    public double LitresPerLap => _model.Power * Seconds * 0.66 / CarModel.JoulesPerLitre;

    /// <summary>Where each corner is slowest, in metres from the line.</summary>
    public IReadOnlyList<double> Apexes { get; }

    /// <summary>In metres per second.</summary>
    public double SpeedAt(double metres)
    {
        var (i, j, share) = _circuit.Between(metres);
        return _speeds[i] + (_speeds[j] - _speeds[i]) * share;
    }

    private double[] FastestSpeeds()
    {
        var points = _circuit.Points;
        var step = _circuit.Step;
        var speeds = points.Select(point =>
        {
            // The tyres hold more as downforce grows with speed, so solve for it.
            var spare = Math.Abs(point.Curvature) - _model.Grip * _model.DownforceFactor / _model.Mass;
            return spare <= 0 ? _model.TopSpeed : Math.Min(_model.TopSpeed, Math.Sqrt(_model.Grip * CarModel.Gravity / spare));
        }).ToArray();

        // Twice around, so that the end of the lap fits its beginning.
        for (var i = 0; i < speeds.Length * 2; i++)
        {
            var (from, to) = (i % speeds.Length, (i + 1) % speeds.Length);
            var pull = Math.Min(_model.EnginePull(speeds[from]), Left(speeds[from], from)) - _model.Drag(speeds[from]);
            speeds[to] = Math.Min(speeds[to], Math.Sqrt(speeds[from] * speeds[from] + 2 * Math.Max(0, pull) * step));
        }

        for (var i = speeds.Length * 2; i > 0; i--)
        {
            var (from, to) = (i % speeds.Length, (i - 1) % speeds.Length);
            var brake = 0.9 * Left(speeds[from], from) + _model.Drag(speeds[from]);
            speeds[to] = Math.Min(speeds[to], Math.Sqrt(speeds[from] * speeds[from] + 2 * brake * step));
        }

        return speeds;

        // What the tyres have left for speeding up and slowing down while turning.
        double Left(double speed, int at)
        {
            var (hold, side) = (_model.TyreHold(speed), speed * speed * points[at].Curvature);
            return Math.Sqrt(Math.Max(0, hold * hold - side * side));
        }
    }
}
