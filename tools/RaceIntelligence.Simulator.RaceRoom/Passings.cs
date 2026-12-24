namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>When a car was at each place, counted in metres from the start of the race and through all laps.</summary>
internal sealed class Passings
{
    private const double Apart = 10;

    private readonly List<double> _times = [];
    private double _from;
    private (double Distance, double Time) _last;

    /// <summary>Notes that the car has come this far.</summary>
    public void Add(double distance, double time)
    {
        if (_times.Count == 0)
        {
            _from = distance;
            _times.Add(time);
        }

        while (Place(_times.Count) is var next && next <= distance)
        {
            _times.Add(_last.Time + (time - _last.Time) * (next - _last.Distance) / (distance - _last.Distance));
        }

        _last = (distance, time);
    }

    /// <summary>For a place that it has not been at: its start, or the last that was noted.</summary>
    public double At(double distance)
    {
        if (distance <= _from)
        {
            return _times[0];
        }

        if (distance >= _last.Distance)
        {
            return _last.Time;
        }

        var index = (int)((distance - _from) / Apart);
        var next = index + 1 < _times.Count ? (Distance: Place(index + 1), Time: _times[index + 1]) : _last;
        return _times[index] + (next.Time - _times[index]) * (distance - Place(index)) / (next.Distance - Place(index));
    }

    private double Place(int index) => _from + index * Apart;
}
