using Microsoft.EntityFrameworkCore;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class DrivingRepository(RaceRoomDbContext db) : IDrivingReader
{
    public async Task<IReadOnlyList<LapDriving>> ListPedalsAndGearsAsync(
        Guid recordingId, double pressed, double full, CancellationToken ct)
    {
        // As real, because 5 % is stored as a little more, and that would not be 5 any longer.
        // A gear change passes through neutral for a few samples, also when it is on the line.
        var counts = await db.Database.SqlQuery<GearOfLap>(
            $"""
            WITH sample AS (
                SELECT lap_number, (throttle * 100)::real AS throttle, (brake * 100)::real AS brake,
                    last_value(CASE WHEN gear >= 1 THEN gear::integer END) IGNORE NULLS OVER (
                        ORDER BY sequence_number ROWS UNBOUNDED PRECEDING) AS gear
                FROM telemetry_samples
                WHERE recording_id = {recordingId}
            )
            SELECT lap_number AS "LapNumber", gear AS "Gear",
                count(*)::integer AS "Samples",
                count(throttle + brake)::integer AS "WithPedals",
                (count(*) FILTER (WHERE throttle > {full} AND brake IS NOT NULL))::integer AS "FullThrottle",
                (count(*) FILTER (WHERE brake > {pressed} AND throttle IS NOT NULL))::integer AS "Braking",
                (count(*) FILTER (WHERE brake <= {pressed} AND throttle <= {pressed}))::integer AS "NoPedals",
                (count(*) FILTER (WHERE brake > {pressed} AND throttle > {pressed}))::integer AS "BothPedals"
            FROM sample
            GROUP BY lap_number, gear
            """)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return [.. counts
            .GroupBy(count => count.LapNumber)
            .OrderBy(lap => lap.Key)
            .Select(lap => new LapDriving(
                lap.Key,
                lap.Sum(count => count.WithPedals),
                lap.Sum(count => count.FullThrottle),
                lap.Sum(count => count.Braking),
                lap.Sum(count => count.NoPedals),
                lap.Sum(count => count.BothPedals),
                InEachGear(lap)))];
    }

    private static int[] InEachGear(IEnumerable<GearOfLap> counts)
    {
        var known = counts.Where(count => count.Gear is not null).ToDictionary(count => count.Gear!.Value, count => count.Samples);
        return [.. Enumerable.Range(1, known.Keys.DefaultIfEmpty().Max()).Select(gear => known.GetValueOrDefault(gear))];
    }

    private sealed record GearOfLap(
        int LapNumber, int? Gear, int Samples, int WithPedals, int FullThrottle, int Braking, int NoPedals, int BothPedals);
}
