using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class TimingRepository(RaceRoomDbContext db, ILogger<TimingRepository>? logger = null) : ITimingWriter, ITimingReader
{
    /// <summary>The property that ties the cars and their pit visits to their session. The types themselves do not have it.</summary>
    public const string SessionId = nameof(SessionId);

    /// <summary>The same for a snapshot and its recording.</summary>
    public const string RecordingId = nameof(RecordingId);

    /// <summary>Two snapshots that are closer than this are of the same moment. They are taken twice a second.</summary>
    private static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(0.75);

    /// <summary>Two visits of one car that begin closer together than this are the same, seen by two.</summary>
    private static readonly TimeSpan SameVisit = TimeSpan.FromSeconds(5);

    private readonly DriverRepository _drivers = new(db);
    private readonly ContentRepository _content = new(db);

    /// <inheritdoc />
    /// <remarks>
    /// Everything is stored, or nothing is. The search after it can't make the upload fail, because a collector that is
    /// refused a few times stops sending the timing.
    /// </remarks>
    public async Task<int> WriteAsync(Guid recordingId, TimingBatch batch, CancellationToken ct = default)
    {
        var stored = await StoreAsync(recordingId, batch, ct).ConfigureAwait(false);
        if (batch.Laps.Count > 0)
        {
            await TryJoinOthersAsync(recordingId, ct).ConfigureAwait(false);
        }

        return stored;
    }

    private async Task<int> StoreAsync(Guid recordingId, TimingBatch batch, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var recording = await SessionLock.TakeForRecordingAsync(db, recordingId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"There is no recording {recordingId}.");
        // A collector sends them in order, and the same again until it has an answer.
        var added = batch.Snapshots.Where(snapshot => !(snapshot.SnapshotNumber <= recording.LastSnapshotNumber)).ToList();
        if (added.Count == 0)
        {
            return 0;
        }

        recording.LastSnapshotNumber = added.Max(snapshot => snapshot.SnapshotNumber);
        var laps = batch.Laps.Select(lap => lap with { CrossedAtUtc = lap.CrossedAtUtc - recording.ClockAhead }).ToList();
        var numbers = await PutEntriesAsync(recording, [.. batch.Entries.Select(entry => Earlier(entry, recording.ClockAhead))], laps, ct)
            .ConfigureAwait(false);
        await PutLapsAsync(
            recording.SessionId, [.. laps.Select(lap => db.Entry(ToLap(recording, numbers[lap.EntryNumber], lap)).CurrentValues)], ct)
            .ConfigureAwait(false);
        await PutPitVisitsAsync(
            recording.SessionId,
            [.. batch.PitVisits.Select(visit => visit with
            {
                EntryNumber = numbers[visit.EntryNumber], EnteredAtUtc = visit.EnteredAtUtc - recording.ClockAhead,
            })],
            ct).ConfigureAwait(false);
        foreach (var snapshot in await WithoutKnownAsync(recording, added, ct).ConfigureAwait(false))
        {
            db.Entry(snapshot).Property(RecordingId).CurrentValue = recordingId;
            db.Add(snapshot);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var times = added.Select(snapshot => snapshot.CapturedAtUtc - recording.ClockAhead).ToList();
        await DeleteKnownSnapshotsAsync(recording.SessionId, times.Min(), times.Max(), ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return added.Count;
    }

    /// <summary>Stores the cars, and returns which car of the session each number of this collector means.</summary>
    private async Task<Dictionary<int, int>> PutEntriesAsync(
        Recording recording, IReadOnlyList<SessionEntry> entries, IReadOnlyList<TimedLap> laps, CancellationToken ct)
    {
        var numbers = await db.RecordingEntries.AsNoTracking()
            .Where(entry => entry.RecordingId == recording.Id)
            .ToDictionaryAsync(entry => entry.RecordedNumber, entry => entry.EntryNumber, ct)
            .ConfigureAwait(false);
        var stored = await StoredEntriesAsync(recording.SessionId, ct).ConfigureAwait(false);
        entries = await WithDriversAsync(recording, [.. entries.Select(ContentRepository.WithKnownIds)], numbers, stored, ct).ConfigureAwait(false);
        await _content.PutCarsAsync(
            [
                .. entries.Where(entry => !numbers.TryGetValue(entry.EntryNumber, out var number)
                    || (stored[number].SimCarId, stored[number].SimLiveryId) != (entry.SimCarId, entry.SimLiveryId)),
            ],
            ct).ConfigureAwait(false);
        var unknown = entries.Where(entry => !numbers.ContainsKey(entry.EntryNumber)).ToList();
        if (unknown.Count > 0)
        {
            // Of the only one who records, a new number is always a new car.
            var shared = await db.Recordings.AnyAsync(other => other.SessionId == recording.SessionId && other.Id != recording.Id, ct).ConfigureAwait(false);
            var cars = shared ? await CarsAsync(recording.SessionId, ct).ConfigureAwait(false) : [];
            foreach (var car in unknown
                .Select(entry => new TimedCar(entry, [], [.. laps.Where(lap => lap.EntryNumber == entry.EntryNumber)], []))
                .OrderByDescending(car => SessionJoin.Evidence(car, cars)).ToList())
            {
                var entry = car.Entry;
                var number = SessionJoin.FindSame(car, cars.Where(other => !numbers.ContainsValue(other.Entry.EntryNumber)))?.Entry.EntryNumber
                    ?? stored.Keys.DefaultIfEmpty(-1).Max() + 1;
                numbers[entry.EntryNumber] = number;
                db.RecordingEntries.Add(new RecordingEntry
                {
                    RecordingId = recording.Id, RecordedNumber = entry.EntryNumber, SessionId = recording.SessionId, EntryNumber = number,
                });
                Put(recording.SessionId, stored, entry with { EntryNumber = number });
            }
        }

        foreach (var entry in entries.Except(unknown))
        {
            Put(recording.SessionId, stored, entry with { EntryNumber = numbers[entry.EntryNumber] });
        }

        return numbers;
    }

    /// <summary>Says who drives each car. One that is stored keeps its driver, whatever a collector says later.</summary>
    private async Task<IReadOnlyList<SessionEntry>> WithDriversAsync(
        Recording recording, IReadOnlyList<SessionEntry> entries, Dictionary<int, int> numbers, Dictionary<int, SessionEntry> stored, CancellationToken ct)
    {
        var known = entries.Where(entry => numbers.ContainsKey(entry.EntryNumber))
            .ToDictionary(entry => entry.EntryNumber, entry => stored[numbers[entry.EntryNumber]]);
        // Names don't change during a session. The driver's own car is stored before the timing has its name.
        var nameless = await _drivers.FindNamelessAsync([.. known.Values.Select(row => row.DriverId)], ct).ConfigureAwait(false);
        var drivers = await _drivers.PutAsync(
            [.. entries.Where(entry => !known.ContainsKey(entry.EntryNumber)).Select(entry => new SeenDriver(entry.SimDriverId!, entry.DisplayName, SeenAt(entry), entry.IsComputer))],
            [
                .. entries.Where(entry => known.TryGetValue(entry.EntryNumber, out var row) && (row.LastSeenAtUtc is null || nameless.Contains(row.DriverId)))
                    .Select(entry => new SeenName(known[entry.EntryNumber].DriverId, entry.DisplayName, SeenAt(entry))),
            ],
            ct).ConfigureAwait(false);
        return [.. entries.Select(entry => entry with
        {
            DriverId = known.TryGetValue(entry.EntryNumber, out var row) ? row.DriverId : drivers[entry.SimDriverId!],
        })];

        DateTimeOffset SeenAt(SessionEntry entry) => entry.LastSeenAtUtc ?? recording.StartedAt;
    }

    private Task<Dictionary<int, SessionEntry>> StoredEntriesAsync(Guid sessionId, CancellationToken ct) =>
        Of<SessionEntry>(sessionId).AsTracking().ToDictionaryAsync(entry => entry.EntryNumber, ct);

    private void Put(Guid sessionId, Dictionary<int, SessionEntry> stored, SessionEntry entry)
    {
        if (stored.TryGetValue(entry.EntryNumber, out var row))
        {
            db.Entry(row).CurrentValues.SetValues(SessionJoin.Merge(row, entry));
        }
        else
        {
            Add(sessionId, entry);
            stored[entry.EntryNumber] = entry;
        }
    }

    private async Task PutPitVisitsAsync(Guid sessionId, IReadOnlyList<PitVisit> visits, CancellationToken ct)
    {
        if (visits.Count == 0)
        {
            return;
        }

        var numbers = visits.Select(visit => visit.EntryNumber).ToList();
        var stored = await Of<PitVisit>(sessionId)
            .Where(visit => numbers.Contains(visit.EntryNumber))
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var visit in visits)
        {
            var known = stored.Find(other => other.EntryNumber == visit.EntryNumber && (other.EnteredAtUtc - visit.EnteredAtUtc).Duration() < SameVisit);
            if (known is not null)
            {
                // Whoever saw the most of it, and not whoever uploads first.
                if (Seen(visit).CompareTo(Seen(known)) <= 0)
                {
                    continue;
                }

                db.Entry(known).Property(SessionId).CurrentValue = sessionId;
                db.Remove(known);
                stored.Remove(known);
            }

            Add(sessionId, visit);
            stored.Add(visit);
        }

        static (bool, double, DateTimeOffset) Seen(PitVisit visit) => (visit.Stopped, visit.Seconds, visit.EnteredAtUtc);
    }

    /// <param name="laps">With all their columns, also those that only one simulator has.</param>
    private async Task PutLapsAsync(Guid sessionId, IReadOnlyList<PropertyValues> laps, CancellationToken ct)
    {
        if (laps.Count == 0)
        {
            return;
        }

        var entries = laps.Select(lap => lap.GetValue<int>(nameof(Lap.EntryNumber))).Distinct().ToList();
        var numbers = laps.Select(lap => lap.GetValue<int>(nameof(Lap.LapNumber))).Distinct().ToList();
        var stored = await db.Laps.AsTracking()
            .Where(lap => lap.SessionId == sessionId && entries.Contains(lap.EntryNumber) && numbers.Contains(lap.LapNumber))
            .ToDictionaryAsync(lap => (lap.EntryNumber, lap.LapNumber), ct)
            .ConfigureAwait(false);
        foreach (var lap in laps)
        {
            var key = (lap.GetValue<int>(nameof(Lap.EntryNumber)), lap.GetValue<int>(nameof(Lap.LapNumber)));
            if (stored.TryGetValue(key, out var row))
            {
                Complete(row, lap);
            }
            else
            {
                row = new Lap();
                db.Entry(row).CurrentValues.SetValues(lap);
                db.Laps.Add(row);
                stored[key] = row;
            }
        }
    }

    /// <summary>
    /// Puts two reports of one lap together. The driver's own collector knows the time best, and the earliest
    /// recording the rest. Something that is known is never replaced by nothing.
    /// </summary>
    private void Complete(Lap row, PropertyValues lap)
    {
        var isEarlier = lap.GetValue<Guid?>(nameof(Lap.TimedBy)) is { } timedBy && !(row.TimedBy?.CompareTo(timedBy) <= 0);
        var isBetter = row.RecordingId is null && (isEarlier || lap.GetValue<Guid?>(nameof(Lap.RecordingId)) is not null);
        FillIn(db.Entry(row).CurrentValues, lap, name => name is nameof(Lap.LapTime) or nameof(Lap.IsValid) ? isBetter : isEarlier);
    }

    private static void FillIn(PropertyValues row, PropertyValues other, Func<string, bool> prefersOther)
    {
        foreach (var property in row.Properties)
        {
            var (first, second) = prefersOther(property.Name) ? (other[property], row[property]) : (row[property], other[property]);
            // Of the sectors each can know others, and an empty list is nothing known.
            row[property] = (first, second) is (float?[] some, float?[] others)
                ? Enumerable.Range(0, Math.Max(some.Length, others.Length))
                    .Select(i => some.ElementAtOrDefault(i) ?? others.ElementAtOrDefault(i)).ToArray()
                : first ?? second;
        }
    }

    private static Lap ToLap(Recording recording, int entryNumber, TimedLap lap) => new()
    {
        SessionId = recording.SessionId,
        EntryNumber = entryNumber,
        LapNumber = lap.LapNumber,
        LapTime = lap.LapTimeMs is { } milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : null,
        SectorTimesMs = lap.SectorTimesMs,
        IsValid = lap.IsValid,
        Position = lap.Position,
        CrossedAt = lap.CrossedAtUtc,
        GameSeconds = lap.GameSeconds,
        TimedBy = recording.Id,
    };

    /// <summary>Leaves out the moments that an earlier recording of the session has.</summary>
    private async Task<IEnumerable<TimingSnapshot>> WithoutKnownAsync(Recording recording, List<TimingSnapshot> snapshots, CancellationToken ct)
    {
        var (from, to) = (snapshots.Min(snapshot => snapshot.CapturedAtUtc) - SameMoment, snapshots.Max(snapshot => snapshot.CapturedAtUtc) + SameMoment);
        List<DateTimeOffset> known = [];
        foreach (var other in await db.Recordings.AsNoTracking()
            .Where(other => other.SessionId == recording.SessionId && other.Id.CompareTo(recording.Id) < 0)
            .ToListAsync(ct).ConfigureAwait(false))
        {
            var ahead = other.ClockAhead - recording.ClockAhead;
            var (first, last) = (from + ahead, to + ahead);
            var times = await db.TimingSnapshots
                .Where(snapshot => EF.Property<Guid>(snapshot, RecordingId) == other.Id && snapshot.CapturedAtUtc >= first && snapshot.CapturedAtUtc <= last)
                .Select(snapshot => snapshot.CapturedAtUtc)
                .ToListAsync(ct).ConfigureAwait(false);
            known.AddRange(times.Select(time => time - ahead));
        }

        return snapshots.Where(snapshot => !known.Exists(time => (time - snapshot.CapturedAtUtc).Duration() <= SameMoment));
    }

    /// <summary>
    /// Every moment is stored once, from the earliest recording that has it. So the result is the same whoever uploads first.
    /// </summary>
    /// <remarks>
    /// OFFSET 0 and LIMIT 1 do not change what is found. Without them PostgreSQL makes one join of it all, which reads every
    /// snapshot of the session and compares each of them with all the others. With them it looks up the times in the index:
    /// once for each recording, and once for each snapshot.
    /// </remarks>
    private Task DeleteKnownSnapshotsAsync(Guid sessionId, DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            DELETE FROM timing_snapshots
            WHERE (recording_id, snapshot_number) IN (
                SELECT recording.id, snapshot.snapshot_number
                FROM recordings recording
                CROSS JOIN LATERAL (
                    SELECT snapshot_number, captured_at_utc FROM timing_snapshots
                    WHERE recording_id = recording.id
                      AND captured_at_utc BETWEEN {from}::timestamptz + recording.clock_ahead - {SameMoment}::interval
                                              AND {to}::timestamptz + recording.clock_ahead + {SameMoment}::interval
                    OFFSET 0) snapshot
                WHERE recording.session_id = {sessionId}
                  AND EXISTS (
                    SELECT FROM recordings earlier
                    CROSS JOIN LATERAL (
                        SELECT FROM timing_snapshots
                        WHERE recording_id = earlier.id
                          AND captured_at_utc BETWEEN snapshot.captured_at_utc - recording.clock_ahead + earlier.clock_ahead - {SameMoment}::interval
                                                  AND snapshot.captured_at_utc - recording.clock_ahead + earlier.clock_ahead + {SameMoment}::interval
                        LIMIT 1) known
                    WHERE earlier.session_id = {sessionId} AND earlier.id < recording.id))
            """, ct);

    /// <summary>
    /// Makes one session of all that are the same race as this recording. Whoever uploads last finds the others.
    /// </summary>
    /// <remarks>
    /// It first looks without a lock, because nearly always there is nothing to join. Two who upload at the same moment each
    /// look after they have stored theirs, so the last one of them sees both.
    /// </remarks>
    public async Task JoinOthersAsync(Guid recordingId, CancellationToken ct = default)
    {
        await using (await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false))
        {
            if (await FindSameAsync(recordingId, ct).ConfigureAwait(false) is null)
            {
                return;
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await SessionLock.TakeForJoiningAsync(db, recordingId, ct).ConfigureAwait(false);
        // Two know more together, so one that was not certain before can be now.
        while (await FindSameAsync(recordingId, ct).ConfigureAwait(false) is var (into, from, ahead))
        {
            await JoinAsync(into, from, ahead, ct).ConfigureAwait(false);
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The same, but it only logs when that goes wrong. What is stored is fine without it, and the next lap, the end of
    /// the recording and <see cref="JoinAllAsync"/> try again.
    /// </summary>
    internal async Task TryJoinOthersAsync(Guid recordingId, CancellationToken ct)
    {
        try
        {
            await JoinOthersAsync(recordingId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            logger?.LogError(ex, "Could not look for others in the race of recording {RecordingId}. It is tried again.", recordingId);
        }
    }

    /// <summary>The same for every recording that started after this.</summary>
    public async Task JoinAllAsync(DateTimeOffset since, CancellationToken ct = default)
    {
        foreach (var recording in await db.Recordings.Where(recording => recording.StartedAt >= since)
            .OrderBy(recording => recording.Id).Select(recording => recording.Id).ToListAsync(ct).ConfigureAwait(false))
        {
            await TryJoinOthersAsync(recording, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Finds another session of the same race: the one that stays, the one that goes, and how far the clock of the second is
    /// ahead of that of the first.
    /// </summary>
    private async Task<(Guid Into, Guid From, TimeSpan Ahead)?> FindSameAsync(Guid recordingId, CancellationToken ct)
    {
        var session = await db.Recordings.Where(recording => recording.Id == recordingId).Select(recording => recording.Session!)
            .AsNoTracking().SingleAsync(ct).ConfigureAwait(false);
        var off = TimeSpan.FromSeconds(SessionJoin.MostClockDifference);
        var first = await Of<SessionEntry>(session.Id).MinAsync(entry => entry.FirstSeenAtUtc, ct).ConfigureAwait(false) - off;
        var last = await Of<SessionEntry>(session.Id).MaxAsync(entry => entry.LastSeenAtUtc, ct).ConfigureAwait(false) + off;
        var candidates = await db.Sessions.AsNoTracking()
            .Where(other => other.Id != session.Id && other.TrackLayoutId != null && other.TrackLayoutId == session.TrackLayoutId
                && other.SessionType == session.SessionType
                && (other.Iteration == null || session.Iteration == null || other.Iteration == session.Iteration)
                && db.SessionEntries.Any(entry => EF.Property<Guid>(entry, SessionId) == other.Id && entry.LastSeenAtUtc >= first && entry.FirstSeenAtUtc <= last))
            .Select(other => other.Id)
            .ToListAsync(ct).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            return null;
        }

        var cars = await CarsAsync(session.Id, ct).ConfigureAwait(false);
        foreach (var other in candidates)
        {
            var others = await CarsAsync(other, ct).ConfigureAwait(false);
            if (SessionJoin.ClockDifference(others, cars) is { } ahead)
            {
                return session.Id.CompareTo(other) < 0 ? (session.Id, other, ahead) : (other, session.Id, -ahead);
            }
        }

        return null;
    }

    /// <summary>Moves everything of one session to another, which began earlier.</summary>
    /// <param name="into">The session that stays.</param>
    /// <param name="from">The one that goes.</param>
    /// <param name="ahead">How far its clock is ahead of the other one.</param>
    private async Task JoinAsync(Guid into, Guid from, TimeSpan ahead, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var cars = (await CarsAsync(into, ct).ConfigureAwait(false)).ToList();
        var stored = await StoredEntriesAsync(into, ct).ConfigureAwait(false);
        var laps = await db.Laps.AsTracking().Where(lap => lap.SessionId == from).ToListAsync(ct).ConfigureAwait(false);
        var recorded = (await db.Laps.Where(lap => lap.SessionId == into && lap.RecordingId != null)
            .Select(lap => new { lap.EntryNumber, lap.LapNumber }).ToListAsync(ct).ConfigureAwait(false))
            .ToLookup(lap => lap.EntryNumber, lap => lap.LapNumber);
        var numbers = new Dictionary<int, int>();
        var lapsOf = laps.ToLookup(lap => lap.EntryNumber);
        var others = (await Of<SessionEntry>(from).ToListAsync(ct).ConfigureAwait(false)).Select(entry => new TimedCar(
            Earlier(entry, ahead), [], [.. lapsOf[entry.EntryNumber].Select(ToTimedLap).Select(lap => lap with { CrossedAtUtc = lap.CrossedAtUtc - ahead })], []));
        foreach (var car in others.ToList().OrderByDescending(car => SessionJoin.Evidence(car, cars))
            .ThenBy(car => car.Entry.EntryNumber).ToList())
        {
            var own = lapsOf[car.Entry.EntryNumber].ToList();
            // A lap can only have the telemetry of one recording, so two that have one cannot become the same.
            var same = SessionJoin.FindSame(car, cars.Where(other => !own.Exists(lap =>
                lap.RecordingId is not null && recorded[other.Entry.EntryNumber].Contains(lap.LapNumber))));
            var number = same?.Entry.EntryNumber ?? stored.Keys.DefaultIfEmpty(-1).Max() + 1;
            cars.RemoveAll(other => other.Entry.EntryNumber == number);
            numbers[car.Entry.EntryNumber] = number;
            Put(into, stored, car.Entry with { EntryNumber = number });
        }

        await PutLapsAsync(into, [.. laps.Select(Moved)], ct).ConfigureAwait(false);
        await PutPitVisitsAsync(
            into,
            [.. (await Of<PitVisit>(from).ToListAsync(ct).ConfigureAwait(false))
                .Select(visit => visit with { EntryNumber = numbers[visit.EntryNumber], EnteredAtUtc = visit.EnteredAtUtc - ahead })],
            ct).ConfigureAwait(false);
        foreach (var recording in await db.Recordings.AsTracking().Where(recording => recording.SessionId == from).ToListAsync(ct).ConfigureAwait(false))
        {
            recording.SessionId = into;
            recording.EntryNumber = numbers[recording.EntryNumber];
            recording.ClockAhead += ahead;
        }

        foreach (var entry in await db.RecordingEntries.AsTracking().Where(entry => entry.SessionId == from).ToListAsync(ct).ConfigureAwait(false))
        {
            entry.SessionId = into;
            entry.EntryNumber = numbers[entry.EntryNumber];
        }

        var sessions = await db.Sessions.AsTracking().Where(session => session.Id == into || session.Id == from).ToDictionaryAsync(session => session.Id, ct)
            .ConfigureAwait(false);
        FillIn(db.Entry(sessions[into]).CurrentValues, db.Entry(sessions[from]).CurrentValues, _ => false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        await db.Laps.Where(lap => lap.SessionId == from).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await Of<PitVisit>(from).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await Of<SessionEntry>(from).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Sessions.Where(session => session.Id == from).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        db.ChangeTracker.Clear();
        await DeleteKnownSnapshotsAsync(into, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddYears(1000), ct).ConfigureAwait(false);

        PropertyValues Moved(Lap lap)
        {
            var values = db.Entry(lap).CurrentValues.Clone();
            values[nameof(Lap.SessionId)] = into;
            values[nameof(Lap.EntryNumber)] = numbers[lap.EntryNumber];
            values[nameof(Lap.CrossedAt)] = lap.CrossedAt - ahead;
            return values;
        }
    }

    /// <summary>What a clock shows that is this much behind.</summary>
    private static SessionEntry Earlier(SessionEntry entry, TimeSpan by) =>
        entry with { FirstSeenAtUtc = entry.FirstSeenAtUtc - by, LastSeenAtUtc = entry.LastSeenAtUtc - by };

    private void Add<T>(Guid sessionId, T value)
        where T : class
    {
        db.Entry(value).Property(SessionId).CurrentValue = sessionId;
        db.Add(value);
    }

    public async Task<IReadOnlyList<TimedCar>> ListCarsAsync(Guid sessionId, CancellationToken ct = default)
    {
        // One moment for all of it.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        var cars = await CarsAsync(sessionId, ct).ConfigureAwait(false);
        var drivers = await _drivers.DescribeAsync([.. cars.Select(car => car.Entry.DriverId).Distinct()], ct).ConfigureAwait(false);
        var models = await _content.FindCarsAsync([.. cars.Select(car => car.Entry.SimCarId).OfType<string>().Distinct()], ct).ConfigureAwait(false);
        return
        [
            .. cars.Select(car => car with { Entry = Complete(car.Entry) }),
        ];

        SessionEntry Complete(SessionEntry entry)
        {
            var driver = drivers[entry.DriverId];
            var model = entry.SimCarId is null ? null : models[entry.SimCarId];
            return entry with
            {
                DisplayName = driver.Name,
                IsComputer = driver.IsComputer,
                SimCarClassId = model?.CarClassId?.ToString(CultureInfo.InvariantCulture),
                SimManufacturerId = model?.ManufacturerId?.ToString(CultureInfo.InvariantCulture),
            };
        }
    }

    /// <summary>
    /// Without what belongs to the driver: the name, and whether it is a computer. And without what belongs to the model of the
    /// car: the class and the manufacturer.
    /// </summary>
    private async Task<IReadOnlyList<TimedCar>> CarsAsync(Guid sessionId, CancellationToken ct)
    {
        var entries = await Of<SessionEntry>(sessionId)
            .Where(entry => entry.LastSeenAtUtc != null)
            .OrderBy(entry => entry.EntryNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var recordings = await db.Recordings
            .Where(recording => recording.SessionId == sessionId)
            .OrderBy(recording => recording.Id)
            .Select(recording => new { recording.EntryNumber, recording.Id })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var laps = await db.Laps.AsNoTracking()
            .Where(lap => lap.SessionId == sessionId)
            .OrderBy(lap => lap.LapNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var visits = await Of<PitVisit>(sessionId)
            .OrderBy(visit => visit.EnteredAtUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var recordingsOf = recordings.ToLookup(recording => recording.EntryNumber, recording => recording.Id);
        var lapsOf = laps.ToLookup(lap => lap.EntryNumber, ToTimedLap);
        var visitsOf = visits.ToLookup(visit => visit.EntryNumber);
        return
        [
            .. entries.Select(entry => new TimedCar(
                entry, [.. recordingsOf[entry.EntryNumber]], [.. lapsOf[entry.EntryNumber]], [.. visitsOf[entry.EntryNumber]])),
        ];
    }

    private static TimedLap ToTimedLap(Lap lap) => new()
    {
        EntryNumber = lap.EntryNumber,
        LapNumber = lap.LapNumber,
        CrossedAtUtc = lap.CrossedAt,
        Position = lap.Position,
        LapTimeMs = (float?)lap.LapTime?.TotalMilliseconds,
        SectorTimesMs = lap.SectorTimesMs,
        IsValid = lap.IsValid,
        GameSeconds = lap.GameSeconds,
    };

    public async Task<IReadOnlyList<TimingSnapshot>> ReadAsync(
        Guid sessionId, DateTimeOffset? after, int limit, CancellationToken ct = default)
    {
        // One moment for all of it. The session can become part of another one in between.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        var alone = await db.Recordings.CountAsync(recording => recording.SessionId == sessionId, ct).ConfigureAwait(false) <= 1;
        var rows = await db.TimingSnapshots.AsNoTracking()
            .Include(snapshot => snapshot.Cars)
            .Join(
                db.Recordings.Where(recording => recording.SessionId == sessionId),
                snapshot => EF.Property<Guid>(snapshot, RecordingId),
                recording => recording.Id,
                (snapshot, recording) => new { Snapshot = snapshot, recording.Id, At = snapshot.CapturedAtUtc - recording.ClockAhead })
            .Where(row => after == null || row.At > after)
            .OrderBy(row => row.At)
            .Take(limit)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var numbers = await db.RecordingEntries.AsNoTracking()
            .Where(entry => entry.SessionId == sessionId)
            .ToDictionaryAsync(entry => (entry.RecordingId, entry.RecordedNumber), entry => entry.EntryNumber, ct)
            .ConfigureAwait(false);
        return
        [
            .. rows.Select(row => row.Snapshot with
            {
                CapturedAtUtc = row.At,
                SimulationTime = alone ? row.Snapshot.SimulationTime : null,
                Cars =
                [
                    .. row.Snapshot.Cars
                        .Select(car => car with { EntryNumber = numbers[(row.Id, car.EntryNumber)] })
                        .OrderBy(car => car.EntryNumber),
                ],
            }),
        ];
    }

    private IQueryable<T> Of<T>(Guid sessionId)
        where T : class =>
        db.Set<T>().AsNoTracking().Where(row => EF.Property<Guid>(row, SessionId) == sessionId);
}
