namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>When a car was at each place, counted in metres from the start of the race and through all laps.</summary>
internal sealed class Passings
{
    private const double Apart = 10;

    // Evenly far apart, and twice at the same place where it stood still: when it came and when it left.
    private readonly List<(double Distance, double Time)> _marks = [];
    private (double Distance, double Time) _last;
    private double? _stoodUntil;

    /// <summary>Notes that the car has come this far.</summary>
    public void Add(double distance, double time)
    {
        if (_marks.Count == 0)
        {
            _marks.Add((distance, time));
        }
        else if (distance <= _last.Distance)
        {
            if (_stoodUntil is null)
            {
                _marks.Add(_last);
            }

            _stoodUntil = time;
            return;
        }
        else if (_stoodUntil is { } left)
        {
            _marks.Add((_last.Distance, left));
            _stoodUntil = null;
        }

        if (distance >= _marks[^1].Distance + Apart)
        {
            _marks.Add((distance, time));
        }

        _last = (distance, time);
    }

    /// <summary>When it left a place. For one that it has not been at: its start, or when it came to the last one.</summary>
    public double At(double distance)
    {
        if (distance < _marks[0].Distance)
        {
            return _marks[0].Time;
        }

        if (distance >= _last.Distance)
        {
            return _last.Time;
        }

        var (low, high) = (0, _marks.Count);
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            (low, high) = _marks[middle].Distance <= distance ? (middle, high) : (low, middle);
        }

        var (from, to) = (_marks[low], high < _marks.Count ? _marks[high] : _last);
        return from.Time + (to.Time - from.Time) * (distance - from.Distance) / (to.Distance - from.Distance);
    }
}
