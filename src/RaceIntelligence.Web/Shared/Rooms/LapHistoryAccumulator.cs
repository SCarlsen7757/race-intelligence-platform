using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// Every completed lap the hub has watched go by, per driver.
/// </summary>
/// <remarks>
/// <para>
/// The one piece of live state that is deliberately <i>not</i> "the latest value wins". Everything
/// else on this path describes a moment and is worthless once a newer moment exists; a stint is the
/// opposite — its meaning is the shape of the whole sequence, and a race engineer reading tyre
/// degradation off five laps needs all five. It is still not storage: the archive path owns
/// permanence, and this is forgotten with the room.
/// </para>
/// <para>
/// <b>Fed from the selected snapshot, not from one publisher's frame.</b> The room hands this
/// whichever snapshot the tower is projected from, so when
/// <c>LiveRoom.SelectSnapshotLocked</c> switches publishers mid-race the accumulator simply keeps
/// reading the same driver keys from a different source. What makes that safe is that recording is
/// <b>idempotent by lap number</b>: a snapshot from a publisher that is a lap behind reports a lap
/// number already recorded and produces nothing, so a switch can neither duplicate a lap nor skip
/// one.
/// </para>
/// <para>
/// <b>Guarded by the lock of LiveRoomRegistry.</b> Nothing here is thread-safe on its own — it is only
/// ever touched through a <c>LiveRoom</c>, and those are only touched while that lock is held.
/// </para>
/// </remarks>
internal sealed class LapHistoryAccumulator
{
    /// <summary>
    /// The most laps kept for one driver before the oldest are dropped.
    /// </summary>
    /// <remarks>
    /// Bounded because a room outlives any one session's sanity: an endurance race, or a practice
    /// server left running overnight, would otherwise grow this without limit for every car on the
    /// grid. 512 laps is well beyond any real session — the longest Le Mans is under 400 — so the
    /// cap is a memory backstop rather than a limit anybody is expected to reach. When it does bite,
    /// the oldest laps go and the wire says so, because a truncated history that claims to be
    /// complete would have a race engineer reading a stint that starts in the wrong place.
    /// </remarks>
    public const int MaxLapsPerDriver = 512;

    /// <summary>
    /// How long a driver must be at no laps before their old ones are forgotten. A collector that is a moment behind
    /// the one before it can still have a driver at zero who has just completed the first lap.
    /// </summary>
    internal static readonly TimeSpan BeganAgainAfter = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, DriverLapHistory> _drivers = [with(StringComparer.Ordinal)];

    public LapHistoryAccumulator()
    {
    }

    /// <summary>Goes on from what another hub had recorded.</summary>
    public LapHistoryAccumulator(IReadOnlyDictionary<string, SavedLaps> saved)
    {
        foreach (var (driverKey, laps) in saved)
        {
            _drivers[driverKey] = new DriverLapHistory(laps);
        }
    }

    public Dictionary<string, SavedLaps> ToSaved() => _drivers.ToDictionary(driver => driver.Key, driver => driver.Value.ToSaved());

    /// <summary>
    /// Applies a standings snapshot, returning the driver keys whose history gained a lap.
    /// </summary>
    /// <remarks>
    /// Returning only what changed is what keeps the broadcast proportional to laps completed
    /// rather than to snapshots received: standings arrive at 10 Hz and a lap finishes about once a
    /// minute, so all but a handful of calls return nothing at all.
    /// </remarks>
    /// <param name="standings">The snapshot.</param>
    /// <param name="receivedAtUtc">When it came.</param>
    public IReadOnlyList<string> Observe(SessionStandings standings, DateTimeOffset receivedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(standings);

        List<string>? changed = null;

        foreach (var driver in standings.Drivers)
        {
            string key = driver.SimDriverId;

            if (!_drivers.TryGetValue(key, out var history))
            {
                history = new DriverLapHistory();
                _drivers[key] = history;
            }

            if (history.Observe(driver, receivedAtUtc))
            {
                (changed ??= []).Add(key);
            }
        }

        return changed ?? (IReadOnlyList<string>)[];
    }

    /// <summary>Adds what somebody else has seen of the same session. Returns the drivers whose history gained something.</summary>
    public IReadOnlyList<string> Add(LapHistoryAccumulator other)
    {
        List<string> changed = [];
        foreach (var (key, theirs) in other._drivers)
        {
            if (!_drivers.TryGetValue(key, out var ours))
            {
                _drivers[key] = ours = new DriverLapHistory();
            }

            if (ours.Add(theirs))
            {
                changed.Add(key);
            }
        }

        return changed;
    }

    /// <summary>The laps of all drivers together that have a time.</summary>
    public int TimedLaps => _drivers.Values.Sum(history => history.TimedLaps);

    /// <summary>Every driver who has ever been seen, also those who have not completed a lap.</summary>
    public IEnumerable<string> Drivers => _drivers.Keys;

    /// <summary>
    /// Whether this driver's most recently completed lap was valid, for the tower's last-lap column.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The tower cannot answer this from a standings snapshot, and the reason is the same one this
    /// class already carries <c>_lapInProgressValid</c> for: the simulator's flag describes the lap
    /// <i>in progress</i>. Reading it against the previous lap's time — which the tower did until
    /// this existed — strikes a clean lap through the moment the driver puts a wheel off on the next
    /// one, and leaves the lap that was actually binned looking legitimate.
    /// </para>
    /// <para>
    /// <see langword="null"/> for a driver with no recorded laps, and for a lap recorded while the
    /// publisher was away and so never described by a snapshot. Both mean "not known", which is not
    /// the same as invalid.
    /// </para>
    /// </remarks>
    public bool? LastCompletedLapValidFor(string driverKey) =>
        _drivers.TryGetValue(driverKey, out var history) ? history.LastCompletedLapValid : null;

    /// <summary>
    /// The full history for one driver, as a copy that later laps don't change.
    /// </summary>
    public (IReadOnlyList<LapRecord> Laps, bool Truncated) SnapshotFor(string driverKey) =>
        _drivers.TryGetValue(driverKey, out var history)
            ? history.Snapshot()
            : ([], false);

    /// <summary>One driver's laps, and what it takes to know when the next one is complete.</summary>
    private sealed class DriverLapHistory
    {
        private readonly List<LapRecord> _laps = [];

        private int _highestRecorded;
        private bool _seeded;
        private bool _truncated;

        /// <summary>
        /// The <c>CurrentLapValid</c> flag as of the previous observation.
        /// </summary>
        /// <remarks>
        /// The whole reason this field exists. <c>CurrentLapValid</c> describes the lap
        /// <i>in progress</i>, so by the time a snapshot reports the lap count has gone up, the flag
        /// on that same snapshot has already moved on to the new lap. The validity that belongs to
        /// the lap just completed is the one observed a tick earlier, which is what this holds.
        /// </remarks>
        private bool? _lapInProgressValid;

        /// <summary>Since when every snapshot says that this driver has no laps, while there are some here.</summary>
        private DateTimeOffset? _atZeroSinceUtc;

        /// <summary>When the newest snapshot with completed laps came. An older one can still be shown after it.</summary>
        private DateTimeOffset _hadLapsAtUtc;

        public DriverLapHistory()
        {
        }

        public DriverLapHistory(SavedLaps saved)
        {
            _laps.AddRange(saved.Laps);
            _seeded = saved.HighestRecorded is not null;
            _highestRecorded = saved.HighestRecorded ?? 0;
            _truncated = saved.Truncated;
            _lapInProgressValid = saved.LapInProgressValid;
            _hadLapsAtUtc = saved.HadLapsAtUtc;
        }

        public SavedLaps ToSaved() => new([.. _laps], _seeded ? _highestRecorded : null, _truncated, _lapInProgressValid, _hadLapsAtUtc);

        public int TimedLaps => _laps.Count(lap => lap.LapTimeMs is not null);

        public bool Observe(DriverStanding driver, DateTimeOffset receivedAtUtc)
        {
            // Without a lap count there is no edge to trigger on. Ignored entirely rather than
            // treated as zero: a simulator that does not report lap counts must produce no history,
            // not a history that restarts from lap 1 on every snapshot.
            if (driver.CompletedLaps is not { } completed)
            {
                return false;
            }

            if (completed > 0)
            {
                _hadLapsAtUtc = Later(receivedAtUtc, _hadLapsAtUtc);
                _atZeroSinceUtc = null;
            }

            // First sighting seeds the counter and records nothing. The snapshot's PreviousLapTime
            // may well describe a real lap, but the hub has no way to tell whether it belongs to
            // this session or is left over from the previous one the simulator ran — and a history
            // whose first row might be from another session is worse than one that starts where the
            // hub started watching.
            if (!_seeded)
            {
                _seeded = true;
                _highestRecorded = completed;
                _lapInProgressValid = driver.CurrentLapValid;
                return false;
            }

            // The driver has begun again from zero. Those laps have the numbers of the ones before.
            if (completed == 0 && _highestRecorded > 0)
            {
                _atZeroSinceUtc ??= Later(receivedAtUtc, _hadLapsAtUtc);
                if (receivedAtUtc - _atZeroSinceUtc < BeganAgainAfter)
                {
                    return false;
                }

                _laps.Clear();
                _truncated = false;
                _atZeroSinceUtc = null;
                _highestRecorded = 0;
                _lapInProgressValid = driver.CurrentLapValid;
                return true;
            }

            if (completed <= _highestRecorded)
            {
                _lapInProgressValid = driver.CurrentLapValid;
                return false;
            }

            // One record per lap actually completed, not one per observation — mirroring the
            // connector's own lap emission. Standings arrive far faster than laps finish, so this
            // loop runs once in normal operation; it runs more only when a publisher was away for
            // longer than a lap, and then the laps it missed are recorded with their timings
            // unknown rather than silently absent. Only the newest is described by this snapshot,
            // so giving the others its numbers would attribute one lap's time to several.
            bool? validity = completed == _highestRecorded + 1 ? _lapInProgressValid : null;
            for (int lapNumber = _highestRecorded + 1; lapNumber <= completed; lapNumber++)
            {
                bool describedByThisSnapshot = lapNumber == completed;

                Append(new LapRecord(
                    lapNumber,
                    describedByThisSnapshot ? LiveTowerProjector.ToMilliseconds(driver.PreviousLapTime) : null,
                    describedByThisSnapshot ? LiveTowerProjector.ToMilliseconds(driver.PreviousSectorTimes) : [],
                    describedByThisSnapshot ? validity : null));
            }

            _highestRecorded = completed;
            _lapInProgressValid = driver.CurrentLapValid;
            return true;
        }

        public bool Add(DriverLapHistory other)
        {
            var known = _laps.ToDictionary(lap => lap.LapNumber);
            var gained = false;
            foreach (var theirs in other._laps)
            {
                var ours = known.GetValueOrDefault(theirs.LapNumber);
                var both = ours is null ? theirs : Combine(ours, theirs);
                if (both != ours)
                {
                    known[theirs.LapNumber] = both;
                    gained = true;
                }
            }

            // Counted from the last lap on the list, or from where the first of them began. The other may only have
            // begun to count at a later lap, and the next timing still has the time of that one.
            var highest = known.Count > 0 ? known.Keys.Max()
                : _seeded && other._seeded ? Math.Min(_highestRecorded, other._highestRecorded)
                : _seeded ? _highestRecorded : other._highestRecorded;
            if (!_seeded || highest != _highestRecorded)
            {
                _lapInProgressValid = other._seeded && highest == other._highestRecorded ? other._lapInProgressValid : null;
            }

            _highestRecorded = highest;
            _hadLapsAtUtc = Later(other._hadLapsAtUtc, _hadLapsAtUtc);
            _atZeroSinceUtc = null;
            _seeded |= other._seeded;

            if (!gained)
            {
                return false;
            }

            _laps.Clear();
            _truncated |= other._truncated;
            for (var number = known.Keys.Min(); number <= _highestRecorded; number++)
            {
                // Neither of them saw the end of the lap when it is in no list.
                Append(known.GetValueOrDefault(number) ?? new LapRecord(number, null, [], null));
            }

            return true;
        }

        private static DateTimeOffset Later(DateTimeOffset one, DateTimeOffset other) => one > other ? one : other;

        /// <summary>One lap that two have seen, with what only one of them knows.</summary>
        private static LapRecord Combine(LapRecord ours, LapRecord theirs) => ours with
        {
            LapTimeMs = ours.LapTimeMs ?? theirs.LapTimeMs,
            SectorMs = Combine(ours.SectorMs, theirs.SectorMs),
            Valid = ours.Valid ?? theirs.Valid,
        };

        /// <summary>The very same list when there is nothing to add, so that the lap still equals what it was.</summary>
        private static IReadOnlyList<double?> Combine(IReadOnlyList<double?> ours, IReadOnlyList<double?> theirs) =>
            theirs.Where((time, sector) => time is not null && ours.ElementAtOrDefault(sector) is null).Any()
                ? [.. Enumerable.Range(0, Math.Max(ours.Count, theirs.Count)).Select(sector => ours.ElementAtOrDefault(sector) ?? theirs.ElementAtOrDefault(sector))]
                : ours;

        /// <summary>The validity recorded against the newest lap, or null before there is one.</summary>
        public bool? LastCompletedLapValid => _laps.Count > 0 ? _laps[^1].Valid : null;

        public (IReadOnlyList<LapRecord> Laps, bool Truncated) Snapshot() => ([.. _laps], _truncated);

        private void Append(LapRecord lap)
        {
            _laps.Add(lap);

            if (_laps.Count <= MaxLapsPerDriver)
            {
                return;
            }

            // O(n) on a 512-element list, once per lap completed — a few microseconds a minute.
            _laps.RemoveAt(0);
            _truncated = true;
        }
    }
}
