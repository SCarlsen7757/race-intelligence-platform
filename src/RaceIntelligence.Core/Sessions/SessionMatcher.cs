namespace RaceIntelligence.Core.Sessions;

/// <summary>What one driver's game shows of the session that it is in.</summary>
public sealed record SessionView
{
    /// <summary>The driver's own car in <see cref="Cars"/>, or null for somebody who only watches.</summary>
    public string? Me { get; init; }

    /// <summary>
    /// How far around the lap each car is, from 0 to 1. A car has to have the same key in every game that shows it.
    /// </summary>
    public required IReadOnlyDictionary<string, double?> Cars { get; init; }

    /// <summary>Whether this is the first session of its kind, the second and so on. Null when the game doesn't say.</summary>
    public int? Iteration { get; init; }

    public double? SecondsRemaining { get; init; }

    /// <summary>False when the driver is in a menu. The places are old then, and the time is what must be left by now.</summary>
    public bool IsCurrent { get; init; } = true;
}

/// <summary>Whether two views are of the same session, and if not, why.</summary>
public enum SessionMatch
{
    Same,

    /// <summary>One of them only watches, so the other can't see them.</summary>
    OnlyWatches,

    /// <summary>Both are the same driver, who can't prove anything about another one.</summary>
    SameDriver,

    /// <summary>They don't see each other: another server, or one of them has only just joined.</summary>
    NotSeen,

    /// <summary>Such as race 1 and race 2.</summary>
    OtherIteration,

    /// <summary>Another time is left, so it has been started again.</summary>
    OtherTime,

    /// <summary>One of them is in a menu and no time is known, so nothing shows that it hasn't been started again since.</summary>
    TimeUnknown,

    /// <summary>The same cars are somewhere else.</summary>
    OtherPlaces,
}

/// <param name="SharedCars">How many cars are in both views.</param>
/// <param name="CarsWithPlaces">For how many of them both views say where they are.</param>
/// <param name="CarsTogether">How many of those are in the same place.</param>
/// <param name="SecondsApart">How much more time the first view has left than the second.</param>
public readonly record struct SessionComparison(
    SessionMatch Match, int SharedCars, int CarsWithPlaces, int CarsTogether, double? SecondsApart);

/// <summary>
/// Finds out whether two drivers are in the same session on the same server, which no game says itself.
/// Only for two on the same track in the same kind of session.
/// </summary>
/// <remarks>
/// It rests on the two seeing each other, as nobody can be in two sessions at once. Everything else can only
/// speak against it.
/// </remarks>
public static class SessionMatcher
{
    /// <summary>In seconds. Two views are not from exactly the same moment, and one game can be behind the other.</summary>
    public const double TimeTolerance = 5;

    /// <summary>In laps. It is a few seconds of driving.</summary>
    public const double PlaceTolerance = 0.04;

    public static SessionComparison Compare(SessionView one, SessionView other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);

        var (shared, placed, together) = (0, 0, 0);
        foreach (var (car, place) in one.Cars)
        {
            if (!other.Cars.TryGetValue(car, out var otherPlace))
            {
                continue;
            }

            shared++;
            if (place is { } here && otherPlace is { } there)
            {
                placed++;
                var apart = Math.Abs(here - there) % 1;
                together += Math.Min(apart, 1 - apart) <= PlaceTolerance ? 1 : 0;
            }
        }

        var secondsApart = one.SecondsRemaining - other.SecondsRemaining;
        return new SessionComparison(Match(), shared, placed, together, secondsApart);

        SessionMatch Match()
        {
            if (one.Me is null || other.Me is null)
            {
                return SessionMatch.OnlyWatches;
            }

            if (one.Me == other.Me)
            {
                return SessionMatch.SameDriver;
            }

            if (one.Iteration is { } first && other.Iteration is { } second && first != second)
            {
                return SessionMatch.OtherIteration;
            }

            // Somebody in a menu may not know yet who has joined, but the one who has sees them.
            if ((!one.IsCurrent && !other.IsCurrent)
                || (one.IsCurrent && !one.Cars.ContainsKey(other.Me))
                || (other.IsCurrent && !other.Cars.ContainsKey(one.Me)))
            {
                return SessionMatch.NotSeen;
            }

            // Of an old view only the time can still say something: there can't be more of it left now.
            if (!(one.IsCurrent && other.IsCurrent) && secondsApart is null)
            {
                return SessionMatch.TimeUnknown;
            }

            var tooMuch = (one.IsCurrent, other.IsCurrent) switch
            {
                (true, true) => Math.Abs(secondsApart ?? 0),
                (true, false) => secondsApart ?? 0,
                _ => -secondsApart ?? 0,
            };
            if (tooMuch > TimeTolerance)
            {
                return SessionMatch.OtherTime;
            }

            return one.IsCurrent && other.IsCurrent && together * 2 < placed ? SessionMatch.OtherPlaces : SessionMatch.Same;
        }
    }
}
