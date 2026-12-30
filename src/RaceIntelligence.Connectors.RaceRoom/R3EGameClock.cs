using RaceIntelligence.Connectors.RaceRoom.Interop;

namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>
/// The game's own time, also while another car is watched and the game gives none. It is counted on here, as only the
/// connector can see that the game is paused or hangs. The game's own time is taken again as soon as it is back.
/// </summary>
/// <remarks>
/// It is better a little behind than ahead: what is missing comes with the game's own time, but a time that goes back can't
/// be taken out of what is stored. So time only counts once something has moved in it.
/// </remarks>
internal sealed class R3EGameClock
{
    /// <summary>
    /// Seconds, about one reading. Nobody knows when a pause ended, but the time can't stand still for the first cars that
    /// move again.
    /// </summary>
    private const double AfterPause = 0.02;

    private DateTimeOffset _at;
    private bool _wentOn;

    /// <summary>Seconds that have passed since the last time, and how many of them nothing moved in.</summary>
    private double _passed;
    private double _still;

    /// <summary>Null before the game has given a time.</summary>
    public double? Seconds { get; private set; }

    /// <param name="raw">The block.</param>
    /// <param name="isGoingOn">Whether the session goes on: no pause, and no replay, which has a time of its own.</param>
    /// <param name="now">When it was read.</param>
    public void MoveTo(in R3ESharedRaw raw, bool isGoingOn, DateTimeOffset now)
    {
        if (isGoingOn && raw.Player.GameSimulationTicks > 0)
        {
            Seconds = raw.Player.GameSimulationTime;
            (_passed, _still) = (0, 0);
        }
        else if (isGoingOn)
        {
            var passed = (now - _at).TotalSeconds;
            _passed += _wentOn ? passed : Math.Min(passed, AfterPause);
        }

        (_at, _wentOn) = (now, isGoingOn);
    }

    /// <summary>For each time that the cars are read. They are read less often than the block.</summary>
    /// <param name="hasMoved">Whether anything of the session has since the last time.</param>
    public void Look(bool hasMoved)
    {
        if (hasMoved)
        {
            Seconds += _passed - _still;
            _passed = 0;
        }

        _still = _passed;
    }
}
