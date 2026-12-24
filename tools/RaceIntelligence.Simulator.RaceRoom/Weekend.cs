namespace RaceIntelligence.Simulator.RaceRoom;

/// <summary>
/// The sessions that the options ask for, one after another. The same options always give the same ones, so
/// two simulators agree about when each of them begins.
/// </summary>
internal sealed class Weekend(SimulationOptions options)
{
    // Seconds that a session is still reported after its last car has finished.
    private const double AfterTheFinish = 5;

    // Seconds from the end of one session to the start of the next.
    private const double Break = 20;

    private Race? _race;
    private int _next;
    private double? _overAt;

    /// <summary>The session that is on.</summary>
    public Race Race => _race ?? throw new InvalidOperationException("The first session has not begun.");

    /// <summary>When it began, in seconds since the first one did.</summary>
    public double Began { get; private set; }

    /// <summary>Seconds since the first session began.</summary>
    public double Time => Began + Race.Time;

    /// <summary>Goes on to the next session. <c>false</c> when that was the last one.</summary>
    public bool Next()
    {
        if (_next == options.Sessions.Count)
        {
            return false;
        }

        var (kind, seconds) = options.Sessions[_next++];
        var grid = _race?.Kind is RaceRoomSession.Qualify ? _race.Order().Select(car => car.Slot).ToList() : null;
        Began = _race is null ? 0 : Time + Break;
        _race = new Race(RacePlan.For(options, kind, seconds, grid));
        _overAt = null;
        return true;
    }

    /// <summary>Drives the session one step on. <c>false</c> when it has ended.</summary>
    public bool Advance()
    {
        Race.Advance();
        _overAt ??= Race.Over ? Race.Time : null;
        return !(Race.Time > _overAt + AfterTheFinish);
    }
}
