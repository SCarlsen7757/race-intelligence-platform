using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class LapWriter(RaceRoomDbContext db) : ILapWriter
{
    public async Task<RecordLapResult> UpsertAsync(LapInfo lap, CancellationToken ct)
    {
        RaceRoomLapDetails? details;
        try
        {
            details = RaceRoomDetails.FromJson<RaceRoomLapDetails>(lap.Details);
        }
        catch (JsonException ex)
        {
            return new InvalidDetails(ex.Message);
        }

        // The analysis engine owns quality_score. Neither insert nor update supplies it.
        var affected = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO laps (recording_id, lap_number, lap_time, fuel_used, is_valid)
            SELECT id, {lap.LapNumber}, {lap.LapTime}::interval, {details?.FuelUsed}::real, {lap.IsValid}
            FROM recordings WHERE id = {lap.RecordingId}
            ON CONFLICT (recording_id, lap_number) DO UPDATE SET
                lap_time = EXCLUDED.lap_time, fuel_used = EXCLUDED.fuel_used, is_valid = EXCLUDED.is_valid
            """, ct).ConfigureAwait(false);

        return affected == 0 ? new LapRecordingMissing() : new LapRecorded();
    }
}
