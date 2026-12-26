using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>
/// Lets only one at a time write the laps and the timing of all sessions of one type on one track, which are those that
/// can turn out to be the same.
/// </summary>
public static class SessionLock
{
    /// <summary>
    /// Waits for it, and holds it until the transaction ends. Null when there is no such recording. Read nothing that
    /// it protects before this, such as which session the recording is of.
    /// </summary>
    public static async Task<Recording?> TakeForRecordingAsync(RaceRoomDbContext db, Guid recordingId, CancellationToken ct)
    {
        // These stay the same when two sessions become one.
        var kind = await db.Recordings
            .Where(recording => recording.Id == recordingId)
            .Select(recording => new { recording.Session!.TrackLayoutId, recording.Session.SessionType })
            .SingleOrDefaultAsync(ct)
            .ConfigureAwait(false);
        if (kind is null)
        {
            return null;
        }

        var name = $"{kind.TrackLayoutId} {(int)kind.SessionType}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct).ConfigureAwait(false);
        return await db.Recordings.AsTracking().SingleAsync(recording => recording.Id == recordingId, ct).ConfigureAwait(false);
    }
}
