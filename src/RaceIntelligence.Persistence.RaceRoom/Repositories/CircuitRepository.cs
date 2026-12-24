using Microsoft.EntityFrameworkCore;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class CircuitRepository(RaceRoomDbContext db) : ICircuitReader
{
    /// <summary>A lap has to have positions in every one of these equal parts, or some of the circuit is missing.</summary>
    private const int Parts = 20;

    /// <summary>
    /// How many samples a part has to have. The lap counter can change some samples late, about five have been
    /// seen, and those are from the lap beside this one. A part takes seconds, so a whole lap has far more.
    /// </summary>
    private const int LeastInPart = 15;

    public async Task<DrivenLap?> FindLapWithPositionsAsync(Guid recordingId, int mostSamples, CancellationToken ct)
    {
        var layout = await db.Recordings
            .Where(recording => recording.Id == recordingId)
            .Select(recording => recording.Session!.TrackLayoutId)
            .SingleOrDefaultAsync(ct)
            .ConfigureAwait(false);

        // A recording has positions or it has not, so its last sample tells without reading the others.
        var recordings = db.Recordings
            .Where(recording => recording.Id == recordingId || (layout != null && recording.Session!.TrackLayoutId == layout))
            .Where(recording => db.TelemetrySamples
                .Where(sample => sample.RecordingId == recording.Id)
                .OrderByDescending(sample => sample.Timestamp)
                .Select(sample => sample.WorldPositionX)
                .FirstOrDefault() != null);

        // A lap without a time can go through the pits, and one that is not valid can cut a corner.
        var laps = await db.Laps
            .Where(lap => lap.LapTime != null && recordings.Any(recording => recording.Id == lap.RecordingId))
            .OrderByDescending(lap => lap.IsValid == true)
            .ThenByDescending(lap => lap.RecordingId == recordingId)
            .ThenBy(lap => lap.LapTime)
            .Select(lap => new DrivenLap(lap.RecordingId!.Value, lap.LapNumber))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        // One at a time, because it reads every sample of a lap and the first one is nearly always whole.
        foreach (var lap in laps)
        {
            if (await IsWholeAsync(lap, mostSamples, ct).ConfigureAwait(false))
            {
                return lap;
            }
        }

        return null;
    }

    private async Task<bool> IsWholeAsync(DrivenLap lap, int mostSamples, CancellationToken ct)
    {
        var samples = db.TelemetrySamples
            .Where(sample => sample.RecordingId == lap.RecordingId && sample.LapNumber == lap.LapNumber);
        var parts = await samples
            .Where(sample => sample.WorldPositionX != null && sample.WorldPositionZ != null
                && sample.TrackPositionFraction >= 0 && sample.TrackPositionFraction < 1)
            .GroupBy(sample => Math.Floor((double)sample.TrackPositionFraction!.Value * Parts))
            .CountAsync(part => part.Count() >= LeastInPart, ct)
            .ConfigureAwait(false);

        return parts == Parts && await samples.CountAsync(ct).ConfigureAwait(false) <= mostSamples;
    }
}
