namespace RaceIntelligence.Core.Storage;

/// <summary>
/// Finds out whether two stored sessions are the same one, recorded by two drivers, and puts what is known of a car
/// in both together.
/// </summary>
/// <remarks>
/// <see cref="Sessions.SessionMatcher"/> does the same for what is on right now. It compares places and the time that
/// is left, which takes two views of the same moment. The clocks of two computers can be half a minute apart, so of
/// stored sessions it is not known which moments are the same. But every car ends its laps at the same moments for
/// everybody, so those say both that it is the same session and how far the clocks are apart.
/// </remarks>
public static class SessionJoin
{
    /// <summary>Fewer laps that agree could be a coincidence.</summary>
    private const int LeastLaps = 3;

    /// <summary>In seconds. Two collectors look at the game at different moments, and one connection is slower.</summary>
    private const double SameMoment = 1;

    /// <summary>One collector can count a lap a moment after the other.</summary>
    private static readonly TimeSpan MomentBehind = TimeSpan.FromSeconds(5);

    /// <summary>In seconds. A clock that is further off is not one that sets itself.</summary>
    public const double MostClockDifference = 30;

    /// <summary>How far the clock of the first is ahead of that of the second. Null when they are not known to be the same.</summary>
    /// <remarks>The other way around it is exactly the opposite, so it does not matter who uploads first.</remarks>
    public static TimeSpan? ClockDifference(IReadOnlyList<TimedCar> one, IReadOnlyList<TimedCar> other)
    {
        if (!SeeEachOther(one, other))
        {
            return null;
        }

        var shared = 0;
        // Of a session that was started again, each lap is at least a whole lap later.
        var most = MostClockDifference;
        List<double> differences = [];
        foreach (var (lap, same) in SharedLaps(one, other))
        {
            shared++;
            most = Math.Min(most, Math.Min(lap.LapTimeMs ?? float.MaxValue, same.LapTimeMs ?? float.MaxValue) / 2000);
            differences.Add((lap.CrossedAtUtc - same.CrossedAtUtc)!.Value.TotalSeconds);
        }

        differences.RemoveAll(difference => Math.Abs(difference) > most);
        differences.Sort();
        // Where the most of them are close together. There can be several such places next to each other.
        var (first, last, count) = (0, 0, 0);
        for (int from = 0, to = 0; from < differences.Count; from++)
        {
            while (to < differences.Count && differences[to] - differences[from] <= 2 * SameMoment)
            {
                to++;
            }

            first = to - from > count ? from : first;
            last = to - from >= count ? to - 1 : last;
            count = Math.Max(count, to - from);
        }

        return count >= LeastLaps && count * 2 > shared
            ? TimeSpan.FromSeconds((differences[(first + last) / 2] + differences[(first + last + 1) / 2]) / 2)
            : null;
    }

    /// <summary>
    /// The laps that both have of a car. Not when another car with that lap could be meant as well, because it is not known
    /// then which of them is which.
    /// </summary>
    private static IEnumerable<(TimedLap Lap, TimedLap Same)> SharedLaps(IReadOnlyList<TimedCar> one, IReadOnlyList<TimedCar> other)
    {
        // The cars first. There are far fewer of them than laps.
        var theirs = other.Select(car => (car.Entry, Laps: Crossings(car))).ToList();
        var pairs = one
            .Select(car => (car.Entry, Laps: Crossings(car)))
            .SelectMany(_ => theirs, (mine, their) => (Mine: mine, Theirs: their))
            .Where(pair => CanBeSame(pair.Mine.Entry, pair.Theirs.Entry))
            .ToList();
        var ofMine = pairs.ToLookup(pair => pair.Mine.Laps, pair => pair.Theirs.Laps);
        var ofTheirs = pairs.ToLookup(pair => pair.Theirs.Laps, pair => pair.Mine.Laps);
        foreach (var (mine, their) in pairs)
        {
            foreach (var (number, lap) in mine.Laps)
            {
                if (their.Laps.TryGetValue(number, out var same)
                    && ofMine[mine.Laps].Count(laps => laps.ContainsKey(number)) == 1
                    && ofTheirs[their.Laps].Count(laps => laps.ContainsKey(number)) == 1)
                {
                    yield return (lap, same);
                }
            }
        }

        static Dictionary<int, TimedLap> Crossings(TimedCar car) =>
            car.Laps.Where(lap => lap.CrossedAtUtc is not null).ToDictionary(lap => lap.LapNumber);
    }

    /// <summary>Which car of a session this is, or null when it is none of them.</summary>
    /// <param name="car">In the clock of the session, as the others are.</param>
    /// <param name="cars">Those that it can still be.</param>
    public static TimedCar? FindSame(TimedCar car, IEnumerable<TimedCar> cars) => cars
        .Select(other => (Car: other, Fit: Fit(car, other)))
        .Where(match => match.Fit is not null)
        .OrderByDescending(match => match.Fit)
        // Of a driver who has begun again, whoever came later only saw the second one.
        .ThenBy(match => match.Car.Entry.StartedAgain != car.Entry.StartedAgain)
        .ThenBy(match => match.Car.Entry.EntryNumber)
        .FirstOrDefault().Car;

    /// <summary>
    /// How sure it is that it is one of these cars. Whoever is the most sure chooses first, or somebody of whom little is
    /// known could take their place.
    /// </summary>
    public static (bool SameDriver, int Laps) Evidence(TimedCar car, IEnumerable<TimedCar> cars) => cars.Max(other => Fit(car, other)) ?? default;

    /// <summary>
    /// How well two cars fit, or null when they can't be the same. An id says more than laps, as a namesake can cross the line
    /// just behind. But without laps, the id does not say whether it is the car from before the driver began again.
    /// </summary>
    private static (bool SameDriver, int Laps)? Fit(TimedCar one, TimedCar other) =>
        CanBeSame(one.Entry, other.Entry) && Agreeing(one, other) is { } laps
            ? (one.Entry.DriverId is { } driver && driver == other.Entry.DriverId && (laps > 0 || one.Entry.StartedAgain == other.Entry.StartedAgain), laps)
            : null;

    /// <summary>What two collectors know of the same car, in the same clock.</summary>
    public static SessionEntry Merge(SessionEntry stored, SessionEntry other)
    {
        if (stored.LastSeenAtUtc is null || other.LastSeenAtUtc is null)
        {
            var (seen, unseen) = stored.LastSeenAtUtc is null ? (other, stored) : (stored, other);
            return seen with { EntryNumber = stored.EntryNumber, DriverId = seen.DriverId ?? unseen.DriverId };
        }

        var (before, last) = other.LastSeenAtUtc < stored.LastSeenAtUtc ? (other, stored) : (stored, other);
        var (first, second) = stored.FirstSeenAtUtc is null || other.FirstSeenAtUtc < stored.FirstSeenAtUtc ? (other, stored) : (stored, other);
        return last with
        {
            EntryNumber = stored.EntryNumber,
            DriverId = last.DriverId ?? before.DriverId,
            Position = last.Position ?? before.Position,
            PositionInClass = last.PositionInClass ?? before.PositionInClass,
            GridPosition = first.GridPosition ?? second.GridPosition,
            // One of them can be a moment behind.
            CompletedLaps = last.CompletedLaps is null || before.CompletedLaps > last.CompletedLaps ? before.CompletedLaps : last.CompletedLaps,
            FinishStatus = last.FinishStatus is Sessions.DriverFinishStatus.Unavailable ? before.FinishStatus : last.FinishStatus,
            // The other one's can be from a lap that the first has seen.
            EarlierBestLapTimeMs = first.EarlierBestLapTimeMs,
            EarlierBestSectorTimesMs = first.EarlierBestSectorTimesMs,
            FirstSeenAtUtc = first.FirstSeenAtUtc,
            StartedAgain = stored.StartedAgain || other.StartedAgain,
        };
    }

    /// <summary>Nobody can be in two sessions at once, so two drivers who see each other are in the same one, or were.</summary>
    private static bool SeeEachOther(IReadOnlyList<TimedCar> one, IReadOnlyList<TimedCar> other)
    {
        var (seenByOne, seenByOther) = (Seen(one), Seen(other));
        var (mine, theirs) = (Seen(one.Where(car => car.RecordingIds.Count > 0)), Seen(other.Where(car => car.RecordingIds.Count > 0)));
        return mine.Any(me => seenByOther.Exists(car => CanBeSame(me, car))
            && theirs.Exists(them => !CanBeSame(them, me) && seenByOne.Exists(car => CanBeSame(them, car))));

        static List<SessionEntry> Seen(IEnumerable<TimedCar> cars) =>
            [.. cars.Select(car => car.Entry).Where(entry => entry.LastSeenAtUtc is not null)];
    }

    /// <summary>How many laps ended at the same moment. Null when it can't be the same car.</summary>
    private static int? Agreeing(TimedCar one, TimedCar other)
    {
        var laps = other.Laps.Where(lap => lap.CrossedAtUtc is not null).ToDictionary(lap => lap.LapNumber, lap => lap.CrossedAtUtc);
        var (shared, agree) = (0, 0);
        foreach (var lap in one.Laps)
        {
            if (lap.CrossedAtUtc is { } at && laps.TryGetValue(lap.LapNumber, out var otherAt))
            {
                shared++;
                agree += Math.Abs((at - otherAt!.Value).TotalSeconds) <= 2 * SameMoment ? 1 : 0;
            }
        }

        if (shared > 0)
        {
            return agree * 2 > shared ? agree : null;
        }

        // The number of laps only goes up, or it is somebody who has begun again.
        var (before, last) = one.Entry.LastSeenAtUtc < other.Entry.LastSeenAtUtc ? (one.Entry, other.Entry) : (other.Entry, one.Entry);
        var behind = last.LastSeenAtUtc - before.LastSeenAtUtc < MomentBehind ? 1 : 0;
        return last.CompletedLaps + behind < before.CompletedLaps ? null : 0;
    }

    /// <summary>
    /// Whether two collectors can mean the same car. An id says more than a name, as two people can have the same name and one
    /// can change it. Each collector may know other ids, so without both of them the names have to do.
    /// </summary>
    private static bool CanBeSame(SessionEntry one, SessionEntry other) => one.SimCarId == other.SimCarId
        && (one.DriverId is { } driver && other.DriverId is { } otherDriver
            ? driver == otherDriver
            : one.CarNumber == other.CarNumber && one.DisplayName.Trim() == other.DisplayName.Trim());
}
