using Microsoft.EntityFrameworkCore;

namespace RaceIntelligence.Persistence.Core.Repositories;

/// <summary>Lets only one at a time write the laps and the timing of a session.</summary>
/// <remarks>
/// The timing reads a row before it changes it, and a lap has two writers. A collector sends one thing at a time,
/// but a request that it has given up on can still be running.
/// </remarks>
public static class SessionLock
{
    /// <summary>Waits for it, and holds it until the transaction ends. Read nothing that it protects before this.</summary>
    public static Task TakeAsync(TelemetryDbContext db, Guid sessionId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({sessionId.ToString()}, 0))", ct);

    /// <summary>Null when there is no such recording.</summary>
    public static async Task<Guid?> TakeForRecordingAsync(TelemetryDbContext db, Guid recordingId, CancellationToken ct)
    {
        var sessionId = await db.Recordings
            .Where(recording => recording.Id == recordingId)
            .Select(recording => (Guid?)recording.SessionId)
            .SingleOrDefaultAsync(ct)
            .ConfigureAwait(false);
        if (sessionId is { } id)
        {
            await TakeAsync(db, id, ct).ConfigureAwait(false);
        }

        return sessionId;
    }
}
