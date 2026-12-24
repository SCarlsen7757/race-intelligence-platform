using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Live.Contracts;

/// <summary>What a driver is known by among everybody in one session.</summary>
public static class LiveDriverKey
{
    /// <summary>
    /// The key of a row of the timing: the simulator's driver identity, or else its slot in this session,
    /// or else the display name.
    /// </summary>
    /// <remarks>
    /// The prefixes matter. Without them a driver whose identity is the string <c>"7"</c> and a
    /// driver in slot 7 would collide, and the fallbacks exist precisely for sessions where
    /// identities are missing — which is exactly when such a collision would happen.
    /// </remarks>
    public static string KeyFor(DriverStanding driver)
    {
        ArgumentNullException.ThrowIfNull(driver);

        // Never null in practice: DisplayName is required, so the last fallback always produces a
        // key. The coalesce is for the empty-name case, where the overload declines rather than
        // inventing "name:" — a roster row still needs a key of its own to be counted.
        return KeyFor(driver.SimDriverId, driver.SlotId, driver.DisplayName)
            ?? $"name:{driver.DisplayName}";
    }

    /// <summary>
    /// The same key from loose identity fields, for a car described outside a
    /// <see cref="DriverStanding"/> — the local car of a publishing client, which the hub knows
    /// only from the session announcement.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The whole chain, not just the first step.</b> Tower rows come through
    /// <see cref="KeyFor(DriverStanding)"/> above, with its two fallbacks. A simulator that issues
    /// no identity offline — RaceRoom does not — leaves only those fallbacks, so a key made from
    /// the identity alone would match no row, and the driver's own car would lose its pedals, tyre
    /// data and damage while the tower carries on.
    /// </para>
    /// </remarks>
    /// <returns>
    /// The key, or <see langword="null"/> when nothing identifies the car at all. Null is a real
    /// answer rather than a failure: guessing a row would show a race engineer another driver's
    /// damage, which is worse than showing them none.
    /// </returns>
    public static string? KeyFor(string? simDriverId, int? slotId, string? displayName)
    {
        if (!string.IsNullOrEmpty(simDriverId))
        {
            return $"id:{simDriverId}";
        }

        if (slotId is { } slot)
        {
            return $"slot:{slot}";
        }

        return string.IsNullOrEmpty(displayName) ? null : $"name:{displayName}";
    }
}
