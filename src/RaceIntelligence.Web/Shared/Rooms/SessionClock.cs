using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>How long a room's session has been going on, in the time of the game.</summary>
/// <remarks>
/// <para>
/// Every game counts from its own start, so the times of two collectors cannot be compared. This adds
/// up what passes instead, and carries on from there when another collector takes over.
/// </para>
/// <para>
/// It follows the game and not the hub's clock, because the cars moved by the game's. That keeps lap
/// times and gaps right over an uneven connection, while a game is paused and in a fast replay.
/// </para>
/// </remarks>
internal sealed class SessionClock
{
    /// <summary>
    /// How long a game's time may stand still while its cars move before it is given up on. Shorter is
    /// only the game writing the two at different moments.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private SessionStandings? _last;
    private DateTimeOffset _lastAtUtc;
    private bool _stopped;

    public double Seconds { get; private set; }

    /// <param name="standings">The view of the field that viewers are about to get.</param>
    /// <param name="receivedAtUtc">When it reached the hub, for what the game does not say.</param>
    public void Advance(SessionStandings standings, DateTimeOffset receivedAtUtc)
    {
        // The one that takes over may have last been heard before the one that left.
        if (ReferenceEquals(standings, _last) || (_last is not null && receivedAtUtc < _lastAtUtc))
        {
            return;
        }

        var passed = (receivedAtUtc - _lastAtUtc).TotalSeconds;
        switch (GameStep(standings))
        {
            case null:
                Seconds += _last is null ? 0 : passed;
                break;

            case 0 when Moved(_last!, standings):
                _stopped |= passed >= Patience.TotalSeconds;
                if (!_stopped)
                {
                    // Not taken in, so that nothing is lost if the game's time stays where it is.
                    return;
                }

                Seconds += passed;
                break;

            case { } step:
                // Backwards is a session that started again. Time waits, and goes on from there.
                Seconds += Math.Max(0, step);
                _stopped = _stopped && step == 0;
                break;
        }

        _last = standings;
        _lastAtUtc = receivedAtUtc;
    }

    /// <summary>Seconds since the last view, or null when the two were not timed by the same game.</summary>
    private double? GameStep(SessionStandings standings) =>
        _last?.SessionId == standings.SessionId ? standings.SimulationTime - _last.SimulationTime : null;

    private static bool Moved(SessionStandings before, SessionStandings after) =>
        !before.Drivers.Select(driver => driver.TrackPositionFraction)
            .SequenceEqual(after.Drivers.Select(driver => driver.TrackPositionFraction));
}
