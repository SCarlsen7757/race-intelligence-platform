using Microsoft.EntityFrameworkCore;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class DrivingRepository(RaceRoomDbContext db) : IDrivingReader
{
    public async Task<IReadOnlyList<LapDriving>> ListPedalsAndGearsAsync(
        Guid recordingId, double pressed, double full, CancellationToken ct)
    {
        // As they are stored, or a pedal that is pressed exactly this much could be on either side.
        float pressedShare = (float)(pressed / 100);
        float fullShare = (float)(full / 100);
        // A gear change passes through neutral, which is 0, for a few samples, also when it is on the line. Reverse, and
        // what is not known, are no gear.
        // The last gear is the highest pair of a sample's place and its gear, because arrays compare their first value
        // first. The place and not the number, because two samples can be stored with the same one. last_value with IGNORE
        // NULLS says it plainer, but goes back through all of the neutral again for every sample in it. In a long recording
        // that took half a minute for a car that had stood for two.
        var counts = await db.Database.SqlQuery<GearOfLap>(
            $"""
            WITH placed AS (
                SELECT lap_number, throttle, brake, gear, row_number() OVER (ORDER BY sequence_number, timestamp) AS place
                FROM telemetry_samples
                WHERE recording_id = {recordingId}
            ),
            sample AS (
                SELECT lap_number, throttle, brake,
                    (max(ARRAY[place, coalesce(gear, -1)]) FILTER (WHERE gear IS DISTINCT FROM 0) OVER (
                        ORDER BY place ROWS UNBOUNDED PRECEDING))[2]::integer AS gear
                FROM placed
            )
            SELECT lap_number AS "LapNumber", CASE WHEN gear > 0 THEN gear END AS "Gear",
                count(*)::integer AS "Samples",
                count(throttle + brake)::integer AS "WithPedals",
                (count(*) FILTER (WHERE throttle > {fullShare} AND brake IS NOT NULL))::integer AS "FullThrottle",
                (count(*) FILTER (WHERE brake > {pressedShare} AND throttle IS NOT NULL))::integer AS "Braking",
                (count(*) FILTER (WHERE brake <= {pressedShare} AND throttle <= {pressedShare}))::integer AS "NoPedals",
                (count(*) FILTER (WHERE brake > {pressedShare} AND throttle > {pressedShare}))::integer AS "BothPedals"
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
