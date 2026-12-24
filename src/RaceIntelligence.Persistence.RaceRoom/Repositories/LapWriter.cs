using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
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

        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        if (await SessionLock.TakeForRecordingAsync(db, lap.RecordingId, ct).ConfigureAwait(false) is null)
        {
            return new LapRecordingMissing();
        }

        // The analysis engine owns quality_score, and the timing of all cars the position, the sectors and when
        // the lap ended. A time that only the timing has is kept.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO laps (session_id, entry_number, lap_number, recording_id, lap_time, sector_times_ms, fuel_used, is_valid)
            SELECT session_id, entry_number, {lap.LapNumber}, id, {lap.LapTime}::interval, ARRAY[]::real[], {details?.FuelUsed}::real, {lap.IsValid}
            FROM recordings WHERE id = {lap.RecordingId}
            ON CONFLICT (session_id, entry_number, lap_number) DO UPDATE SET
                recording_id = EXCLUDED.recording_id, lap_time = coalesce(EXCLUDED.lap_time, laps.lap_time),
                fuel_used = EXCLUDED.fuel_used, is_valid = EXCLUDED.is_valid
                -- Somebody who comes back does not take the laps of their own earlier recording.
                WHERE laps.recording_id IS NULL OR laps.recording_id = EXCLUDED.recording_id
            """, ct).ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return new LapRecorded();
    }
}
