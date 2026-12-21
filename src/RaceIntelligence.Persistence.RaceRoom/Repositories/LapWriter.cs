using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class LapWriter(RaceRoomDbContext db) : ILapWriter
{
    public async Task<bool> UpsertAsync(LapInfo lap, CancellationToken ct)
    {
        // The analysis engine owns quality_score. Neither insert nor update supplies it.
        var affected = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO laps (session_id, lap_number, lap_time, fuel_used, avg_speed, max_speed, is_valid)
            SELECT id, {lap.LapNumber}, {lap.LapTime}::interval, {lap.FuelUsed}::real,
                   {lap.AverageSpeed}::real, {lap.MaxSpeed}::real, {lap.IsValid}
            FROM sessions WHERE id = {lap.SessionId}
            ON CONFLICT (session_id, lap_number) DO UPDATE SET
                lap_time = EXCLUDED.lap_time, fuel_used = EXCLUDED.fuel_used,
                avg_speed = EXCLUDED.avg_speed, max_speed = EXCLUDED.max_speed,
                is_valid = EXCLUDED.is_valid
            """, ct).ConfigureAwait(false);

        return affected != 0;
    }
}
