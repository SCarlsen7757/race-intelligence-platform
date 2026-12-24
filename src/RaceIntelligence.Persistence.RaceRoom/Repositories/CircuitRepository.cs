using Microsoft.EntityFrameworkCore;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class CircuitRepository(RaceRoomDbContext db) : ICircuitReader
{
    /// <summary>A lap has to have positions in every one of these equal parts, or some of the circuit is missing.</summary>
    private const int Parts = 20;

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
        var laps = await db.Laps
            .Where(lap => lap.LapTime != null && sessions.Any(session => session.Id == lap.SessionId))
            .OrderByDescending(lap => lap.IsValid)
            .ThenByDescending(lap => lap.SessionId == sessionId)
            .ThenBy(lap => lap.LapTime)
            .Select(lap => new DrivenLap(lap.SessionId, lap.LapNumber))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        // One at a time, because it reads every sample of a lap and the first one is nearly always whole.
        foreach (var lap in laps)
        {
            if (await IsWholeAsync(lap, ct).ConfigureAwait(false))
            {
                return lap;
            }
        }

        return null;
    }

    private async Task<bool> IsWholeAsync(DrivenLap lap, CancellationToken ct) =>
        await db.TelemetrySamples
            .Where(sample => sample.SessionId == lap.SessionId && sample.LapNumber == lap.LapNumber)
            .Where(sample => sample.WorldPositionX != null
                && sample.TrackPositionFraction >= 0 && sample.TrackPositionFraction < 1)
            .Select(sample => Math.Floor((double)sample.TrackPositionFraction!.Value * Parts))
            .Distinct()
            .CountAsync(ct)
            .ConfigureAwait(false) == Parts;
}
