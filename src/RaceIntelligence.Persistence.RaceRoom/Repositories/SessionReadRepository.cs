using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class SessionReadRepository(RaceRoomDbContext db) : ISessionReader
{
    // A session has the id of its first recording, so an id that a session had is still one of a recording.
    public Task<Guid?> FindIdAsync(Guid id, CancellationToken ct) => db.Sessions
        .Where(session => session.Id == id || session.Recordings.Any(recording => recording.Id == id))
        .Select(session => (Guid?)session.Id)
        .SingleOrDefaultAsync(ct);
}
