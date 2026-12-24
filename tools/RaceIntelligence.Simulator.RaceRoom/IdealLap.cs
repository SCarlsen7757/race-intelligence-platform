namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// The fastest that a type of car gets around the circuit: as fast as the tyres hold in the corners, and
/// accelerating and braking as hard as the car can between them.
/// </summary>
internal sealed class IdealLap
{
    private readonly Circuit _circuit;
    private readonly CarModel _model;
    // People don't brake as late as the tyres would allow.
    private const double Braking = 0.68;
    private const double Reserve = 1.05;

    private readonly double[] _speeds;
    private readonly double[] _limits;

    public IdealLap(Circuit circuit, CarModel model)
    {
        _circuit = circuit;
        _model = model;
        (_speeds, _limits) = FastestSpeeds();
        Seconds = Enumerable.Range(0, _speeds.Length).Sum(i => circuit.Step * 2 / (_speeds[i] + _speeds[(i + 1) % _speeds.Length]));
        LitresPerLap = Reserve * Litres();
        Apexes =
        [
            .. Enumerable.Range(0, _speeds.Length)
                .Where(i => _speeds[i] < model.TopSpeed * 0.9 && Enumerable.Range(1, 25).All(j =>
                    _speeds[i] < _speeds[(i - j + _speeds.Length) % _speeds.Length] && _speeds[i] <= _speeds[(i + j) % _speeds.Length]))
                .Select(i => i * circuit.Step),
        ];
    }

    public Circuit Circuit => _circuit;

    public double Seconds { get; }

    /// <summary>What the engine needs for it, and a little to spare.</summary>
    public double LitresPerLap { get; }

    /// <summary>Where each corner is slowest, in metres from the line.</summary>
    public IReadOnlyList<double> Apexes { get; }

    /// <summary>
    /// The speed that the next corner allows, in metres per second. The car can only get there as fast as
    /// its engine takes it.
    /// </summary>
    public double LimitAt(double metres)
    {
        var (i, j, share) = _circuit.Between(metres);
        return _limits[i] + (_limits[j] - _limits[i]) * share;
    }

    private double Litres()
    {
        var joules = 0.0;
        for (var i = 0; i < _speeds.Length; i++)
        {
            var (speed, next) = (_speeds[i], _speeds[(i + 1) % _speeds.Length]);
            var push = (next * next - speed * speed) / (2 * _circuit.Step) + _model.Drag(speed);
            joules += Math.Clamp(push, 0, _model.EnginePull(speed)) * _model.Mass * _circuit.Step;
        }

        return joules / CarModel.JoulesPerLitre;
    }

    private (double[] Speeds, double[] Limits) FastestSpeeds()
    {
        var points = _circuit.Points;
        var step = _circuit.Step;
        var speeds = points.Select(point =>
        {
            // The tyres hold more as downforce grows with speed, so solve for it.
            var spare = Math.Abs(point.Curvature) - _model.Grip * _model.DownforceFactor / _model.Mass;
            return spare <= 0 ? _model.TopSpeed : Math.Min(_model.TopSpeed, Math.Sqrt(_model.Grip * CarModel.Gravity / spare));
        }).ToArray();

        double[] limits = [.. speeds];
        Brake(limits);

        // Twice around, so that the end of the lap fits its beginning.
        for (var i = 0; i < speeds.Length * 2; i++)
        {
            var (from, to) = (i % speeds.Length, (i + 1) % speeds.Length);
            var pull = Math.Min(_model.EnginePull(speeds[from]), Left(speeds[from], from)) - _model.Drag(speeds[from]);
            speeds[to] = Math.Min(speeds[to], Math.Sqrt(speeds[from] * speeds[from] + 2 * Math.Max(0, pull) * step));
        }

        Brake(speeds);
        return (speeds, limits);

        void Brake(double[] line)
        {
            for (var i = line.Length * 2; i > 0; i--)
            {
                var (from, to) = (i % line.Length, (i - 1) % line.Length);
                var brake = Braking * Left(line[from], from) + _model.Drag(line[from]);
                line[to] = Math.Min(line[to], Math.Sqrt(line[from] * line[from] + 2 * brake * step));
            }
        }

        // What the tyres have left for speeding up and slowing down while turning.
        double Left(double speed, int at)
        {
            var (hold, side) = (_model.TyreHold(speed), speed * speed * points[at].Curvature);
            return Math.Sqrt(Math.Max(0, hold * hold - side * side));
        }
    }
}
