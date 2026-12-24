using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class SessionReadRepository(RaceRoomDbContext db) : ISessionReader
{
    public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => db.Sessions.AnyAsync(session => session.Id == id, ct);
}
