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
        return first is { } start && last is { } end ? (start, end) : null;
    }

    public async Task<(DateTimeOffset First, DateTimeOffset Last)?> FindTimingSpanAsync(Guid sessionId, CancellationToken ct)
    {
        var spans = await db.Recordings
            .Where(recording => recording.SessionId == sessionId)
            .Select(recording => new
            {
                recording.ClockAhead,
                First = db.TimingSnapshots.Where(snapshot => EF.Property<Guid>(snapshot, TimingRepository.RecordingId) == recording.Id)
                    .Min(snapshot => (DateTimeOffset?)snapshot.CapturedAtUtc),
                Last = db.TimingSnapshots.Where(snapshot => EF.Property<Guid>(snapshot, TimingRepository.RecordingId) == recording.Id)
                    .Max(snapshot => (DateTimeOffset?)snapshot.CapturedAtUtc),
            })
            .ToListAsync(ct).ConfigureAwait(false);
        return spans.Min(span => span.First - span.ClockAhead) is { } start && spans.Max(span => span.Last - span.ClockAhead) is { } end
            ? (start, end)
            : null;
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
