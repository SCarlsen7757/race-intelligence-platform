using Microsoft.EntityFrameworkCore;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class CircuitRepository(RaceRoomDbContext db) : ICircuitReader
{
    public async Task<DrivenLap?> FindLapWithPositionsAsync(Guid sessionId, CancellationToken ct)
    {
        var layout = await db.Sessions
            .Where(session => session.Id == sessionId)
            .Select(session => session.TrackLayoutId)
            .SingleOrDefaultAsync(ct)
            .ConfigureAwait(false);

        // A session has positions or it has not, so its last sample tells without reading the others.
        var sessions = db.Sessions
            .Where(session => session.Id == sessionId || (layout != null && session.TrackLayoutId == layout))
            .Where(session => db.TelemetrySamples
                .Where(sample => sample.SessionId == session.Id)
                .OrderByDescending(sample => sample.Timestamp)
                .Select(sample => sample.WorldPositionX)
                .FirstOrDefault() != null);

        // A lap without a time can go through the pits, and one that is not valid can cut a corner.
        return await db.Laps
            .Where(lap => lap.LapTime != null && sessions.Any(session => session.Id == lap.SessionId))
            .Where(lap => db.TelemetrySamples.Any(sample =>
                sample.SessionId == lap.SessionId && sample.LapNumber == lap.LapNumber && sample.WorldPositionX != null))
            .OrderByDescending(lap => lap.IsValid)
            .ThenByDescending(lap => lap.SessionId == sessionId)
            .ThenBy(lap => lap.LapTime)
            .Select(lap => new DrivenLap(lap.SessionId, lap.LapNumber))
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }
}
