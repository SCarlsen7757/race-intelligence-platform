namespace RaceIntelligence.Web.Shared.Publishers;

/// <summary>
/// Numbers the connections of collectors, so that a later one has a higher number than those before it, whichever hub they
/// were to.
/// </summary>
/// <remarks>
/// It goes by the clock, because then a hub that has just started need not ask anybody. It also goes on from the highest
/// number that any hub has given, so that it doesn't matter when the clock of one hub is behind.
/// </remarks>
public sealed class ConnectionNumbers(TimeProvider timeProvider)
{
    private long _highest;

    /// <summary>The number of a connection that begins now.</summary>
    public long Next()
    {
        while (true)
        {
            var highest = Volatile.Read(ref _highest);
            var next = Math.Max(highest + 1, timeProvider.GetUtcNow().UtcTicks);
            if (Interlocked.CompareExchange(ref _highest, next, highest) == highest)
            {
                return next;
            }
        }
    }

    /// <summary>Somebody has this number, so the next one is higher.</summary>
    public void Saw(long number)
    {
        var highest = Volatile.Read(ref _highest);
        while (number > highest)
        {
            var before = Interlocked.CompareExchange(ref _highest, number, highest);
            if (before == highest)
            {
                return;
            }

            highest = before;
        }
    }
}
