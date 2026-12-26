using System.Data;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;
using RaceIntelligence.Persistence.RaceRoom.Mapping;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class SessionReadRepository(RaceRoomDbContext db) : ISessionReader
{
    /// <summary>Continue in descending start time and id order, including ties across pages.</summary>
    public async Task<IReadOnlyList<StoredSession>> ListAsync(int limit, SessionCursor? before, string? layoutId, CancellationToken ct)
    {
        var query = db.Sessions.AsNoTracking();
        if (layoutId is not null)
        {
            if (SimIdConverter.Parse(layoutId) is not { } layout)
            {
                return [];
            }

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
                LayoutId = session.TrackLayoutId == null ? null : session.TrackLayoutId.Value.ToString(),
                LayoutLengthMeters = session.LayoutLengthMeters,
                SessionType = session.SessionType,
                Recordings = Array.Empty<StoredRecording>(),
            })
            .ToListAsync(ct).ConfigureAwait(false);
        var ids = sessions.Select(session => session.SessionId).ToList();
        var recordings = await (
            from recording in db.Recordings.AsNoTracking()
            join entry in db.SessionEntries
                on new { recording.SessionId, recording.EntryNumber }
                equals new { SessionId = EF.Property<Guid>(entry, TimingRepository.SessionId), entry.EntryNumber }
            join model in db.Cars on entry.SimCarId equals model.Id into models
            from car in models.DefaultIfEmpty()
            join design in db.Liveries on entry.SimLiveryId equals design.Id into designs
            from livery in designs.DefaultIfEmpty()
            where ids.Contains(recording.SessionId)
            // Their ids begin with the time.
            orderby recording.Id
            select new StoredRecording
            {
                RecordingId = recording.Id,
                SessionId = recording.SessionId,
                EntryNumber = recording.EntryNumber,
                ClockAhead = recording.ClockAhead,
                StartedAtUtc = recording.StartedAt,
                EndedAtUtc = recording.EndedAt,
                DriverId = entry.DriverId,
                // Both are filled in below.
                SimDriverId = string.Empty,
                DriverName = string.Empty,
                CarName = car.Name,
                Details = RecordingMapper.ToDetails(recording.Session!, recording, entry, car, livery),
                DriverMismatch = recording.DriverMismatch,
                LapCount = recording.Laps.Count,
                BestLapTime = recording.Laps.Where(lap => lap.IsValid == true).Min(lap => lap.LapTime),
                HasTelemetry = db.TelemetrySamples.Any(sample => sample.RecordingId == recording.Id),
            }).ToListAsync(ct).ConfigureAwait(false);
        var drivers = await new DriverRepository(db).DescribeAsync([.. recordings.Select(recording => recording.DriverId).Distinct()], ct).ConfigureAwait(false);
        var recordingsOf = recordings
            .Select(recording =>
            {
                var driver = drivers[recording.DriverId];
                return recording with { SimDriverId = driver.SimDriverId, DriverName = driver.Name };
            })
            .ToLookup(recording => recording.SessionId);

        return [.. sessions.Select(session => session with { Recordings = [.. recordingsOf[session.SessionId]] })];
    }
}
