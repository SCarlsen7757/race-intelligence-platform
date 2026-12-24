using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class PlaybackRepository(RaceRoomDbContext db) : IPlaybackReader
{
    public async Task<(DateTimeOffset First, DateTimeOffset Last)?> FindSpanAsync(Guid recordingId, CancellationToken ct)
    {
        // Two short walks from the ends of the primary key, instead of reading the whole session.
        var times = db.TelemetrySamples.AsNoTracking().Where(sample => sample.RecordingId == recordingId);
        var first = await times.OrderBy(sample => sample.Timestamp)
            .Select(sample => (DateTimeOffset?)sample.Timestamp).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var last = await times.OrderByDescending(sample => sample.Timestamp)
            .Select(sample => (DateTimeOffset?)sample.Timestamp).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (first is not { } start || last is not { } end)
        {
            return null;
        }

        // The timing of the others can go on after the driver has stopped.
        var sessionId = await db.Recordings.Where(recording => recording.Id == recordingId)
            .Select(recording => recording.SessionId).SingleAsync(ct).ConfigureAwait(false);
        var timing = db.TimingSnapshots.AsNoTracking()
            .Where(snapshot => EF.Property<Guid>(snapshot, TimingRepository.SessionId) == sessionId);
        var firstTiming = await timing.OrderBy(snapshot => snapshot.SnapshotNumber)
            .Select(snapshot => (DateTimeOffset?)snapshot.CapturedAtUtc).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var lastTiming = await timing.OrderByDescending(snapshot => snapshot.SnapshotNumber)
            .Select(snapshot => (DateTimeOffset?)snapshot.CapturedAtUtc).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return (firstTiming < start ? firstTiming.Value : start, lastTiming > end ? lastTiming.Value : end);
    }

    public async Task<IReadOnlyList<RaceRoomTelemetrySample>> ReadSamplesAsync(
        Guid recordingId, RaceRoomTelemetrySample? after, int limit, CancellationToken ct)
    {
        var samples = db.TelemetrySamples.AsNoTracking().Where(sample => sample.RecordingId == recordingId);
        if (after is not null)
        {
            samples = samples.Where(sample => sample.Timestamp >= after.Timestamp
                && (sample.Timestamp > after.Timestamp || sample.SequenceNumber > after.SequenceNumber));
        }

        var rows = await samples
            .OrderBy(sample => sample.Timestamp)
            .ThenBy(sample => sample.SequenceNumber)
            .Take(limit)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return rows.ConvertAll(row => row.ToDto());
    }

    public async Task<IReadOnlyList<OperatingWindow>> ListOperatingWindowsAsync(Guid recordingId, CancellationToken ct) =>
        await db.OperatingWindows
            .AsNoTracking()
            .Where(row => row.RecordingId == recordingId)
            .OrderBy(row => row.Corner)
            .Select(row => new OperatingWindow(
                (Corner)row.Corner,
                row.Compound,
                row.TyreOptimalCelsius,
                row.TyreColdCelsius,
                row.TyreHotCelsius,
                row.BrakeOptimalCelsius,
                row.BrakeColdCelsius,
                row.BrakeHotCelsius))
            .ToListAsync(ct)
            .ConfigureAwait(false);
}
