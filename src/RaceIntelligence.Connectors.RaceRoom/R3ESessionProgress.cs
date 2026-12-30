using System.Runtime.InteropServices;
using RaceIntelligence.Connectors.RaceRoom.Interop;

namespace RaceIntelligence.Connectors.RaceRoom;

/// <summary>
/// Whether a session goes on and whether it has begun again, also while the block shows another car and says nothing of
/// the player's.
/// </summary>
internal sealed class R3ESessionProgress
{
    /// <summary>
    /// Seconds. The time that is left comes from the server and can be put right a little. It is not looked at either when
    /// less than this was left, as it is not known what the game shows after the clock has run out.
    /// </summary>
    private const float MoreTimeLeft = 5;

    /// <summary>In a restart all cars lose their laps within this time. Those that join again do so one by one.</summary>
    private static readonly TimeSpan Together = TimeSpan.FromSeconds(10);

    /// <summary>
    /// For so long nothing is sent when another car has lost its laps, as the others can follow a moment later. A car that
    /// isn't seen for much longer would lose the time of its lap.
    /// </summary>
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The laps of each other car, and since when it has fewer than that. Somebody else in the same slot is another car.
    /// </summary>
    private Dictionary<(int Slot, int User, int Livery), (int Laps, DateTimeOffset? FewerSince)> _laps = [];
    private R3EDriverData[] _cars = [];
    private bool _hasNews;
    private int _ownTicks;
    private int _ownLaps;
    private float _left = -1;
    private float _leftWhileGreen = -1;
    private bool _hasBeenGreen;
    private bool _hasReturned;

    /// <summary>
    /// Whether the session was restarted while the player didn't drive. What the game says since then belongs to another
    /// recording. When its cars lose their laps one at a time, that can show a moment after the player drives again.
    /// </summary>
    public bool HasBegunAgain { get; private set; }

    /// <summary>Whether the session had moved at the last look.</summary>
    public bool HasMoved { get; private set; }

    /// <summary>Takes in what the game says.</summary>
    /// <param name="raw">The block.</param>
    /// <param name="cars">All cars of about the same moment.</param>
    /// <param name="isOwnCar">Whether the block is about the player's own car, and not one that they watch.</param>
    /// <param name="ownCar">Which of the cars is the player's, if it is there.</param>
    /// <param name="isDriving">
    /// Whether they drive it. A restart is then seen by the clock alone, except right after they are back.
    /// </param>
    /// <param name="isAwaited">Whether the same cars can still say something new.</param>
    /// <param name="now">When it was read.</param>
    /// <returns>Whether there is anything new to send.</returns>
    /// <remarks>
    /// While another car is watched the clock is 0, a race by laps has no time that is left, and one by time can stay at 0 when
    /// it runs out. So the cars count as well, and all that is said of them: the result can come after everybody has stopped.
    /// </remarks>
    public bool Follow(
        in R3ESharedRaw raw, ReadOnlySpan<R3EDriverData> cars, bool isOwnCar, int? ownCar, bool isDriving, bool isAwaited, DateTimeOffset now)
    {
        HasMoved = false;
        // While it loads, the clock is 1 and all of the time is left, which looks like a restart.
        if (cars.IsEmpty || raw.SessionPhase == (int)R3ESessionPhase.Unavailable)
        {
            return false;
        }

        // A clock that is 0 because another car is watched has not moved.
        HasMoved = (isOwnCar && raw.Player.GameSimulationTicks > 0 && raw.Player.GameSimulationTicks != _ownTicks)
            || raw.SessionTimeRemaining != _left
            || !MemoryMarshal.AsBytes(cars).SequenceEqual(MemoryMarshal.AsBytes(_cars.AsSpan()));
        _hasNews |= HasMoved || isAwaited;
        _left = raw.SessionTimeRemaining;
        _cars = cars.ToArray();

        // Both also take in what is new.
        var isLooking = !isDriving || _hasReturned || _laps.Values.Any(car => now - car.FewerSince <= Together);
        _hasReturned = false;
        var isBack = IsBack(in raw, isOwnCar);
        var lapsAreGone = AreLapsGone(cars, ownCar, isLooking, now);
        HasBegunAgain |= isLooking && (isBack || lapsAreGone);
        if (HasBegunAgain || _laps.Values.Any(car => now - car.FewerSince < Hold))
        {
            return false;
        }

        var hasNews = _hasNews || isDriving;
        _hasNews = false;
        return hasNews;
    }

    /// <summary>Looks at the first block in which the player drives again. The restart can have come after the last look.</summary>
    public void Return(in R3ESharedRaw raw)
    {
        _hasReturned = true;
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
    private bool AreLapsGone(ReadOnlySpan<R3EDriverData> cars, int? ownCar, bool isLooking, DateTimeOffset now)
    {
        var known = new Dictionary<(int, int, int), (int Laps, DateTimeOffset? FewerSince)>(cars.Length);
        var (ownHasFewer, haveFewer, haveNotFewer) = (false, 0, 0);
        for (var i = 0; i < cars.Length; i++)
        {
            var laps = cars[i].CompletedLaps;
            if (i == ownCar)
            {
                ownHasFewer = laps >= 0 && laps < _ownLaps;
                haveNotFewer += _ownLaps > 0 && !ownHasFewer ? 1 : 0;
                _ownLaps = laps < 0 || (ownHasFewer && isLooking) ? _ownLaps : laps;
                continue;
            }

            var driver = cars[i].DriverInfo;
            var key = (driver.SlotId, driver.UserId, driver.LiveryId);
            var before = _laps.GetValueOrDefault(key);
            if (laps < 0)
            {
                known[key] = before;
            }
            else if (laps >= before.Laps || !isLooking)
            {
                haveNotFewer += before.Laps > 0 ? 1 : 0;
                known[key] = (laps, null);
            }
            else if (now - (before.FewerSince ?? now) <= Together)
            {
                haveFewer++;
                known[key] = (before.Laps, before.FewerSince ?? now);
            }
            else
            {
                known[key] = (laps, null);
            }
        }

        _laps = known;
        return ownHasFewer || (haveFewer > 1 && haveNotFewer == 0);
    }
}
