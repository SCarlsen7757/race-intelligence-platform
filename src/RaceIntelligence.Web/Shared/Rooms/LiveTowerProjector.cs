using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// Turns a publisher's standings snapshot into the timing tower a browser renders.
/// </summary>
/// <remarks>
/// <para>
/// The one place that decides a car's <see cref="LiveDataTier"/>, and therefore the one place that
/// decides whether a row can be opened into a telemetry panel.
/// </para>
/// <para>
/// <b>It projects a single publisher's view; it does not merge several.</b> When two clients are in
/// one room the hub picks one snapshot rather than combining them field by field. Everyone in that
/// snapshot appears, and every driver running a client is still marked
/// <see cref="LiveDataTier.Self"/> and still gets a focus stream. That keeps this projection a pure
/// function of one snapshot, which is what makes it testable.
/// </para>
/// </remarks>
public static class LiveTowerProjector
{
    /// <summary>
    /// Projects a standings snapshot into tower rows, sorted by position.
    /// </summary>
    /// <param name="standings">The snapshot to project.</param>
    /// <param name="selfDriverKeys">
    /// Driver keys whose own machine is publishing, as produced by
    /// <see cref="LiveRosterFingerprint.KeyFor"/>. Those rows are marked
    /// <see cref="LiveDataTier.Self"/>.
    /// </param>
    /// <param name="previousLapValidFor">
    /// Whether a driver's most recently completed lap was valid, keyed the same way.
    /// <para>
    /// Passed in rather than read off <paramref name="standings"/> because it is not in there to
    /// read: a snapshot's validity flag describes the lap in progress, and the lap just completed was
    /// described by the snapshot before it. Only <c>LapHistoryAccumulator</c> has watched both, which
    /// is why this arrives as a lookup instead of a field — and why the projection stays a pure
    /// function of its arguments, as the rest of this class depends on.
    /// </para>
    /// </param>
    public static IReadOnlyList<TowerRow> Project(
        SessionStandings standings,
        IReadOnlySet<string> selfDriverKeys,
        Func<string, bool?> previousLapValidFor)
    {
        ArgumentNullException.ThrowIfNull(standings);
        ArgumentNullException.ThrowIfNull(selfDriverKeys);
        ArgumentNullException.ThrowIfNull(previousLapValidFor);

        var rows = new List<TowerRow>(standings.Drivers.Count);
        foreach (var driver in standings.Drivers)
        {
            string key = LiveRosterFingerprint.KeyFor(driver);
            rows.Add(ToRow(
                driver,
                key,
                selfDriverKeys.Contains(key) ? LiveDataTier.Self : LiveDataTier.Observed,
                previousLapValidFor(key)));
        }

        // Sorted here rather than in the browser so every viewer of a room renders the same order,
        // and so a client cannot be the thing that decides what "leading" means. Cars with no
        // reported position sort last: a car that has not been placed yet has not retired to the
        // back of the field, and showing it as though it had would be a claim the data does not
        // make.
        rows.Sort(static (left, right) => (left.Position ?? int.MaxValue).CompareTo(right.Position ?? int.MaxValue));

        return rows;
    }

    /// <summary>The key a driver is known by within a room. See <see cref="LiveRosterFingerprint.KeyFor"/>.</summary>
    /// <remarks>
    /// The same key viewers subscribe with, so a focus subscription keeps resolving when two
    /// clients are in one room.
    /// </remarks>
    public static string DriverKeyFor(DriverStanding driver) => LiveRosterFingerprint.KeyFor(driver);

    /// <summary>
    /// The driver key a publisher's local car maps to, or <see langword="null"/> when nothing it
    /// reports identifies that car.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is how a publisher's announced local driver, and the <c>SimDriverId</c> on its
    /// car frames, are matched to a tower row. It runs the <b>same</b> chain
    /// <see cref="DriverKeyFor"/> puts a row through — identity, then slot, then display name —
    /// because a key derived any other way is a key that resolves to no row.
    /// </para>
    /// <para>
    /// Stopping after the identity would not be enough. A simulator that issues account ids only
    /// online — RaceRoom does — has none offline, where the row falls through to <c>slot:</c>. A
    /// null here would then drop every car frame for want of a row to attach it to: a working
    /// timing tower with no telemetry on it.
    /// </para>
    /// <para>
    /// Null still means "do not guess": a publisher that identifies its car no way at all leaves
    /// its rich telemetry unattached rather than landing it on someone else's row.
    /// </para>
    /// </remarks>
    public static string? DriverKeyForLocalCar(string? simDriverId, int? slotId, string? displayName) =>
        LiveRosterFingerprint.KeyFor(simDriverId, slotId, displayName);

    private static TowerRow ToRow(
        DriverStanding driver,
        string driverKey,
        LiveDataTier tier,
        bool? previousLapValid) => new(
        driverKey,
        driver.DisplayName,
        driver.CarNumber,
        driver.SimCarId,
        driver.SimCarClassId,
        driver.Position,
        driver.PositionInClass,
        driver.CompletedLaps,
        driver.TrackPositionFraction,
        driver.Sector,
        ToMilliseconds(driver.CurrentLapTime),
        ToMilliseconds(driver.PreviousLapTime),
        ToMilliseconds(driver.BestLapTime),
        driver.CurrentLapValid,
        previousLapValid,
        ToMilliseconds(driver.CurrentSectorTimes),
        ToMilliseconds(driver.PreviousSectorTimes),
        ToMilliseconds(driver.BestSectorTimes),
        ToMilliseconds(driver.GapToCarAhead),
        ToMilliseconds(driver.GapToCarBehind),
        driver.InPitLane,
        (int)driver.PitLaneState,
        (int)driver.PitStopStatus,
        driver.PitStopCount,
        (int)driver.FinishStatus,
        driver.PenaltyCount,
        tier);

    /// <summary>
    /// Converts a duration to milliseconds for JSON, preserving <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// The null-preservation is the point. A gap that the simulator does not report must not reach
    /// a race engineer as <c>0.0s</c> — that is not a smaller version of "unknown", it is a
    /// different and confident claim, and it is the one someone would make a pit call on.
    /// </remarks>
    internal static double? ToMilliseconds(TimeSpan? value) => value?.TotalMilliseconds;

    internal static IReadOnlyList<double?> ToMilliseconds(IReadOnlyList<TimeSpan?> values)
    {
        if (values.Count == 0)
        {
            return [];
        }

        var converted = new double?[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            converted[i] = ToMilliseconds(values[i]);
        }

        return converted;
    }
}
