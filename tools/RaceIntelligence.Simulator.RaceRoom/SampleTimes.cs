namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// When the collector gets a sample. The game counts its time in steps of 2.5 ms, and is asked about 60
/// times a second. That never comes out even, and now and then the computer is busy.
/// </summary>
internal sealed class SampleTimes(Draw draw, int car)
{
    private const double Tick = 0.0025;

    // How often the time between two samples is this many steps, in thousandths, as measured in a real race.
    private static readonly (int Ticks, int Often)[] Between =
    [
        (3, 6), (4, 19), (5, 140), (6, 464), (7, 284), (8, 44), (9, 8), (10, 3), (11, 4), (12, 13), (13, 12), (14, 2),
    ];

    private long _ticks;
    private int _taken;

    /// <summary>Seconds since the start.</summary>
    public double Next => _ticks * Tick;

    public double Take()
    {
        var time = Next;
        var chance = draw.At(Purpose.Sampling, car, _taken++) * 1000;
        foreach (var (ticks, often) in Between)
        {
            chance -= often;
            if (chance < 0)
            {
                _ticks += ticks;
                return time;
            }
        }

        // Once in a thousand it takes much longer.
        _ticks += 15 + (int)(chance * 13);
        return time;
    }

    public void SkipTo(double seconds) => _ticks = Math.Max(_ticks, (long)Math.Ceiling(seconds / Tick - 1e-6));
}
