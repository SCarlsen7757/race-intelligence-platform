using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Who may write the laps and the timing of a session, and who may make one session of two.</summary>
/// <remarks>
/// <para>
/// There are two locks, always taken in this order. The first is for all sessions of one type on one track, which are those
/// that can turn out to be the same. Everybody who writes shares it, and whoever joins two has it alone. The second is for one
/// session, and only one at a time has it.
/// </para>
/// <para>
/// Never take the first alone in a transaction that shares it already. Two that do so wait for each other forever.
/// </para>
/// </remarks>
public static class SessionLock
{
    /// <summary>
    /// Waits until nobody else writes to the session of this recording, and holds it until the transaction ends. Null when
    /// there is no such recording. Read nothing that it protects before this, such as which session the recording is of.
    /// </summary>
    public static async Task<Recording?> TakeForRecordingAsync(RaceRoomDbContext db, Guid recordingId, CancellationToken ct)
    {
        if (await FindKindAsync(db, recordingId, ct).ConfigureAwait(false) is not { } kind)
        {
            return null;
        }

        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared(hashtextextended({kind}, 0))", ct).ConfigureAwait(false);
        // From here on it stays the same one.
        var session = await db.Recordings.Where(recording => recording.Id == recordingId).Select(recording => recording.SessionId)
            .SingleAsync(ct).ConfigureAwait(false);
        await TakeAsync(db, $"session {session}", ct).ConfigureAwait(false);
        return await db.Recordings.AsTracking().SingleAsync(recording => recording.Id == recordingId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits until nobody writes to any session that this one could be the same as, and holds it until the transaction ends.
    /// </summary>
    public static async Task TakeForJoiningAsync(RaceRoomDbContext db, Guid recordingId, CancellationToken ct)
    {
        if (await FindKindAsync(db, recordingId, ct).ConfigureAwait(false) is { } kind)
        {
            await TakeAsync(db, kind, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The type and the track, which stay the same when two sessions become one.</summary>
    private static async Task<string?> FindKindAsync(RaceRoomDbContext db, Guid recordingId, CancellationToken ct) =>
        await db.Recordings
            .Where(recording => recording.Id == recordingId)
            .Select(recording => new { recording.Session!.TrackLayoutId, recording.Session.SessionType })
            .SingleOrDefaultAsync(ct)
            .ConfigureAwait(false) is { } session
            ? $"{session.TrackLayoutId} {(int)session.SessionType}"
            : null;

    private static Task TakeAsync(RaceRoomDbContext db, string name, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct);
}
