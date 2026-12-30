using RaceIntelligence.Connectors.RaceRoom.Interop;

namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>
/// The game's own time, also while another car is watched and the game gives none. It is counted on here, as only the
/// connector can see that the game is paused. The game's own time is taken again as soon as it is back.
/// </summary>
internal sealed class R3EGameClock
{
    private DateTimeOffset _at;
    private bool _wentOn;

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
        }
        else if (isGoingOn && _wentOn)
        {
            Seconds += (now - _at).TotalSeconds;
        }

        (_at, _wentOn) = (now, isGoingOn);
    }
}
