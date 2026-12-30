using RaceIntelligence.Connectors.RaceRoom.Interop;

namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>
/// Whether a session goes on and whether it has begun again, also while the block shows another car and says nothing of
/// the player's.
/// </summary>
/// <param name="ownId">The id of the player at this computer.</param>
internal sealed class R3ESessionProgress(string ownId)
{
    /// <summary>
    /// Seconds. The time that is left comes from the server and can be put right a little. It is not looked at either when
    /// less than this was left, as it is not known what the game shows after the clock has run out.
    /// </summary>
    private const float MoreTimeLeft = 5;

    /// <summary>The most laps each car had, and where it was. Somebody else in the same slot is another car.</summary>
    private Dictionary<(int Slot, int User, int Livery), (int Laps, float Place)> _cars = [];
    private int _ticks;
    private int _ownTicks;
    private float _left = -1;
    private float _leftWhileGreen = -1;

    /// <summary>
    /// Whether the session was restarted while the player didn't drive. What the game says since then belongs to another
    /// recording.
    /// </summary>
    public bool HasBegunAgain { get; private set; }

    /// <summary>Takes in what the game says.</summary>
    /// <param name="raw">The block.</param>
    /// <param name="cars">All cars of about the same moment.</param>
    /// <param name="isOwnCar">Whether the block is about the player's own car, and not one that they watch.</param>
    /// <param name="isDriving">Whether they drive it. A restart is then seen by the clock alone.</param>
    /// <returns>Whether anything has moved since the last time.</returns>
    /// <remarks>
    /// While another car is watched the clock is 0, a race by laps has no time that is left, and one by time can stay at 0 when
    /// it runs out. So the cars count as well.
    /// </remarks>
    public bool Follow(in R3ESharedRaw raw, ReadOnlySpan<R3EDriverData> cars, bool isOwnCar, bool isDriving)
    {
        // While it loads, the clock is 1 and all of the time is left, which looks like a restart.
        if (cars.IsEmpty || raw.SessionPhase == (int)R3ESessionPhase.Unavailable)
        {
            return false;
        }

        var ticks = raw.Player.GameSimulationTicks;
        var hasMoved = ticks != _ticks || raw.SessionTimeRemaining != _left;
        _ticks = ticks;
        _left = raw.SessionTimeRemaining;

        // Asked one by one, as each also takes in what is new.
        var isClockBack = isOwnCar && HasClockGoneBack(in raw);
        var hasMoreTime = HasMoreTimeLeft(in raw);
        var lapsAreGone = AreLapsGone(cars, ref hasMoved);
        HasBegunAgain |= !isDriving && (isClockBack || hasMoreTime || lapsAreGone);
        return hasMoved;
    }

    /// <summary>
    /// A clock of 0 is not looked at: a block that is read just as the player goes to watch another car can have it, and
    /// after a restart the next one is low as well.
    /// </summary>
    private bool HasClockGoneBack(in R3ESharedRaw raw)
    {
        var ticks = raw.Player.GameSimulationTicks;
        if (ticks <= 0)
        {
            return false;
        }

        var isBack = ticks < _ownTicks;
        _ownTicks = ticks;
        return isBack;
    }

    /// <summary>Only while the race is on, as a countdown and the time after the flag can be something else.</summary>
    private bool HasMoreTimeLeft(in R3ESharedRaw raw)
    {
        if (raw.SessionPhase != (int)R3ESessionPhase.Green || raw.SessionTimeRemaining < 0)
        {
            return false;
        }

        var hasMore = _leftWhileGreen >= MoreTimeLeft && raw.SessionTimeRemaining > _leftWhileGreen + MoreTimeLeft;
        _leftWhileGreen = raw.SessionTimeRemaining;
        return hasMore;
    }

    /// <summary>
    /// Whether the player's own car has fewer laps than it had, or all of the others that had any. One other car that is
    /// back at 0 is somebody who joined again.
    /// </summary>
    private bool AreLapsGone(ReadOnlySpan<R3EDriverData> cars, ref bool hasMoved)
    {
        var now = new Dictionary<(int, int, int), (int Laps, float Place)>(cars.Length);
        var (ownHasFewer, haveFewer, haveNotFewer) = (false, 0, 0);
        foreach (ref readonly var car in cars)
        {
            var driver = car.DriverInfo;
            var key = (driver.SlotId, driver.UserId, driver.LiveryId);
            var laps = car.CompletedLaps;
            if (_cars.TryGetValue(key, out var before))
            {
                hasMoved |= car.LapDistanceFraction != before.Place || laps > before.Laps;
                if (before.Laps > 0 && laps >= 0)
                {
                    var hasFewer = laps < before.Laps;
                    ownHasFewer |= hasFewer && R3EDriverRoster.PlayerIdOf(driver.UserId) == ownId;
                    haveFewer += hasFewer ? 1 : 0;
                    haveNotFewer += hasFewer ? 0 : 1;
                }

                laps = Math.Max(laps, before.Laps);
            }

            now[key] = (laps, car.LapDistanceFraction);
        }

        _cars = now;
        return ownHasFewer || (haveFewer > 1 && haveNotFewer == 0);
    }
}
