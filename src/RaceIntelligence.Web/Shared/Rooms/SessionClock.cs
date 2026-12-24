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
/// <param name="sharedTime">Whether all who send go by the same time, as they do in a replay.</param>
internal sealed class SessionClock(bool sharedTime = false)
{
    /// <summary>
    /// How long a game's time may stand still while its cars move before it is given up on. Shorter is
    /// only the game writing the two at different moments.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    private SessionStandings? _last;
    private DateTimeOffset _lastAtUtc;
    private bool _stopped;

    /// <summary>Seconds of the hub's time that were added while the game's stood still.</summary>
    private double _filledIn;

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
            case < 0 when sharedTime:
                // Only late. What it says has been counted already.
                return;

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
                _filledIn += passed;
                break;

            case 0:
                break;

            case { } step:
                // Backwards is a session that started again. Time waits, and goes on from there.
                // A game that catches up all at once has part of its step added already.
                Seconds += Math.Max(0, step >= _filledIn ? step - _filledIn : step);
                _stopped = false;
                _filledIn = 0;
                break;
        }

        _last = standings;
        _lastAtUtc = receivedAtUtc;
    }

    /// <summary>Seconds since the last view, or null when the two were not timed by the same game.</summary>
    private double? GameStep(SessionStandings standings) =>
        (sharedTime || _last?.RecordingId == standings.RecordingId)
        && standings.SimulationTime - _last?.SimulationTime is { } step
        && double.IsFinite(step)
            ? step
            : null;

    /// <summary>Whether any car has. One that joined, left or changed position has not moved by that.</summary>
    private static bool Moved(SessionStandings before, SessionStandings after)
    {
        var places = new Dictionary<string, float?>();
        foreach (var driver in before.Drivers)
        {
            places[LiveTowerProjector.DriverKeyFor(driver)] = driver.TrackPositionFraction;
        }

        return after.Drivers.Any(driver =>
            places.TryGetValue(LiveTowerProjector.DriverKeyFor(driver), out var place)
            && place != driver.TrackPositionFraction);
    }
}
