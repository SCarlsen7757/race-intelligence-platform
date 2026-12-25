using System.Data;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class SessionReadRepository(RaceRoomDbContext db) : ISessionReader
{
    /// <summary>Continue in descending start time and id order, including ties across pages.</summary>
    public async Task<IReadOnlyList<StoredSession>> ListAsync(int limit, SessionCursor? before, Guid? layoutId, CancellationToken ct)
    {
        var query = db.Sessions.AsNoTracking();
        if (layoutId is { } layout)
        {
            query = query.Where(session => session.TrackLayoutId == layout);
        }

        if (before is { } cursor)
        {
            query = cursor.SessionId is { } id
                ? query.Where(session => session.StartedAt < cursor.StartedAt
                    || (session.StartedAt == cursor.StartedAt && session.Id.CompareTo(id) < 0))
                : query.Where(session => session.StartedAt < cursor.StartedAt);
        }

        return await ReadAsync(
            query.OrderByDescending(session => session.StartedAt).ThenByDescending(session => session.Id).Take(limit), ct).ConfigureAwait(false);
    }

    public async Task<StoredSession?> FindAsync(Guid id, CancellationToken ct) =>
        (await ReadAsync(With(id), ct).ConfigureAwait(false)).SingleOrDefault();

    public Task<Guid?> FindIdAsync(Guid id, CancellationToken ct) =>
        With(id).Select(session => (Guid?)session.Id).SingleOrDefaultAsync(ct);

    // A session has the id of its first recording, so an id that a session had is still one of a recording.
    private IQueryable<Session> With(Guid id) => db.Sessions.AsNoTracking()
        .Where(session => session.Id == id || session.Recordings.Any(recording => recording.Id == id));

    private async Task<IReadOnlyList<StoredSession>> ReadAsync(IQueryable<Session> query, CancellationToken ct)
    {
        // One moment for all of it. A session can become part of another one in between.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        var sessions = await query
            .Select(session => new StoredSession
            {
                SessionId = session.Id,
                StartedAtUtc = session.StartedAt,
                TrackName = session.TrackLayout == null ? null : session.TrackLayout.Track!.Name,
                LayoutName = session.TrackLayout == null ? null : session.TrackLayout.Name,
                LayoutId = session.TrackLayoutId,
                // RaceRoom reports a length it does not know as zero or less.
                LayoutLengthMeters = session.TrackLayout == null || session.TrackLayout.LengthMeters <= 0
                    ? null
                    : session.TrackLayout.LengthMeters,
                SessionType = session.SessionType,
                Recordings = Array.Empty<StoredRecording>(),
            })
            .ToListAsync(ct).ConfigureAwait(false);
        var ids = sessions.Select(session => session.SessionId).ToList();
        var recordings = await db.Recordings.AsNoTracking()
            .Where(recording => ids.Contains(recording.SessionId))
            // Their ids begin with the time.
            .OrderBy(recording => recording.Id)
            .Join(
                db.SessionEntries,
                recording => new { recording.SessionId, recording.EntryNumber },
                entry => new { SessionId = EF.Property<Guid>(entry, TimingRepository.SessionId), entry.EntryNumber },
                RecordingReadRepository.ToStored(db))
            .ToListAsync(ct).ConfigureAwait(false);
        var drivers = new DriverRepository(db);
        var offline = await drivers.FindOfflineAsync(
            [.. recordings.Where(recording => recording.DriverId is null).Select(recording => recording.SessionId).Distinct()], ct).ConfigureAwait(false);
        recordings =
        [
            .. recordings.Select(recording => offline.TryGetValue((recording.SessionId, recording.EntryNumber), out var driverId)
                ? recording with { DriverId = driverId }
                : recording),
        ];
        var known = await drivers.DescribeAsync(
            [.. recordings.Select(recording => recording.DriverId).OfType<Guid>().Distinct()], ct).ConfigureAwait(false);
        var recordingsOf = recordings
            .Select(recording => recording.DriverId is { } driverId && known.TryGetValue(driverId, out var driver)
                ? recording with { DriverName = driver.Name }
                : recording)
            .ToLookup(recording => recording.SessionId);

        return [.. sessions.Select(session => session with { Recordings = [.. recordingsOf[session.SessionId]] })];
    }
}
