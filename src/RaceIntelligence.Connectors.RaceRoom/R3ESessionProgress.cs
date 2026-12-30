using System.Runtime.InteropServices;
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

    /// <summary>In a restart all cars lose their laps within this time. Those that join again do so one by one.</summary>
    private static readonly TimeSpan Together = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The laps of each car, and since when it has fewer than that. Somebody else in the same slot is another car.
    /// </summary>
    private Dictionary<(int Slot, int User, int Livery), (int Laps, DateTimeOffset? FewerSince)> _laps = [];
    private R3EDriverData[] _cars = [];
    private int _ownTicks;
    private float _left = -1;
    private float _leftWhileGreen = -1;
    private bool _hasBeenGreen;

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
    /// <param name="now">When it was read.</param>
    /// <returns>Whether there is anything new since the last time.</returns>
    /// <remarks>
    /// While another car is watched the clock is 0, a race by laps has no time that is left, and one by time can stay at 0 when
    /// it runs out. So the cars count as well, and all that is said of them: the result can come after everybody has stopped.
    /// </remarks>
    public bool Follow(in R3ESharedRaw raw, ReadOnlySpan<R3EDriverData> cars, bool isOwnCar, bool isDriving, DateTimeOffset now)
    {
        // While it loads, the clock is 1 and all of the time is left, which looks like a restart.
        if (cars.IsEmpty || raw.SessionPhase == (int)R3ESessionPhase.Unavailable)
        {
            return false;
        }

        // A clock that is 0 because another car is watched has not moved.
        var isNew = (isOwnCar && raw.Player.GameSimulationTicks > 0 && raw.Player.GameSimulationTicks != _ownTicks)
            || raw.SessionTimeRemaining != _left
            || !MemoryMarshal.AsBytes(cars).SequenceEqual(MemoryMarshal.AsBytes(_cars.AsSpan()));
        _left = raw.SessionTimeRemaining;
        _cars = cars.ToArray();

        // Both also take in what is new.
        var isBack = IsBack(in raw, isOwnCar);
        var lapsAreGone = AreLapsGone(cars, now);
        HasBegunAgain |= !isDriving && (isBack || lapsAreGone);
        return isNew;
    }

    /// <summary>Looks at the first block in which the player drives again. The restart can have come after the last look.</summary>
    public void Return(in R3ESharedRaw raw)
    {
        if (raw.SessionPhase != (int)R3ESessionPhase.Unavailable)
        {
            HasBegunAgain |= IsBack(in raw, isOwnCar: true);
        }
    }

    /// <summary>Whether the clock, the time that is left or the phase is that of an earlier moment.</summary>
    private bool IsBack(in R3ESharedRaw raw, bool isOwnCar)
    {
        // Asked one by one, as each also takes in what is new.
        var isClockBack = isOwnCar && HasClockGoneBack(in raw);
        var hasMoreTime = HasMoreTimeLeft(in raw);
        var isBeforeStart = IsBeforeTheStartAgain(in raw);
        return isClockBack || hasMoreTime || isBeforeStart;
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

    /// <summary>The garage is no sign, as that phase is about the player and not about the race.</summary>
    private bool IsBeforeTheStartAgain(in R3ESharedRaw raw)
    {
        var isBefore = (R3ESessionPhase)raw.SessionPhase is R3ESessionPhase.Gridwalk or R3ESessionPhase.Formation or R3ESessionPhase.Countdown;
        var isAgain = isBefore && _hasBeenGreen;
        _hasBeenGreen = !isBefore && (_hasBeenGreen || raw.SessionPhase == (int)R3ESessionPhase.Green);
        return isAgain;
    }

    /// <summary>
    /// Whether the player's own car has fewer laps than it had, or all of the others that had any. One other car that is
    /// back at 0 is somebody who joined again.
    /// </summary>
    private bool AreLapsGone(ReadOnlySpan<R3EDriverData> cars, DateTimeOffset now)
    {
        var known = new Dictionary<(int, int, int), (int Laps, DateTimeOffset? FewerSince)>(cars.Length);
        var (ownHasFewer, haveFewer, haveNotFewer) = (false, 0, 0);
        foreach (ref readonly var car in cars)
        {
            var driver = car.DriverInfo;
            var key = (driver.SlotId, driver.UserId, driver.LiveryId);
            var before = _laps.GetValueOrDefault(key);
            if (car.CompletedLaps >= before.Laps)
            {
                known[key] = (car.CompletedLaps, null);
                haveNotFewer += before.Laps > 0 ? 1 : 0;
                continue;
            }

            var since = before.FewerSince ?? now;
            if (car.CompletedLaps < 0 || now - since <= Together)
            {
                known[key] = (before.Laps, car.CompletedLaps < 0 ? before.FewerSince : since);
                haveFewer += car.CompletedLaps < 0 ? 0 : 1;
                ownHasFewer |= car.CompletedLaps >= 0 && R3EDriverRoster.PlayerIdOf(driver.UserId) == ownId;
            }
            else
            {
                known[key] = (car.CompletedLaps, null);
            }
        }

        _laps = known;
        return ownHasFewer || (haveFewer > 1 && haveNotFewer == 0);
    }
}
