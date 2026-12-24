using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class PlaybackRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Every_sample_is_read_once_and_as_it_was_recorded()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        var batch = SampleFactory.TelemetryBatch(id, 6, anchor: Start);
        // Two that were taken at the same moment, on both sides of a page.
        batch = [.. batch, new RaceRoomReading(SampleFactory.TelemetrySample(id, 100, batch[1].Sample.Timestamp))];
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, batch);

        var recording = new PlaybackRepository(db);
        var read = new List<RaceRoomTelemetrySample>();
        while (await recording.ReadSamplesAsync(id, read.LastOrDefault(), 2, TestContext.Current.CancellationToken) is { Count: > 0 } page)
        {
            read.AddRange(page);
        }

        read.Select(sample => sample.SequenceNumber).ShouldBe([0, 1, 100, 2, 3, 4, 5]);
        read[1].ShouldBe(batch[1].Sample);
    }

    [Fact]
    public async Task A_recording_lasts_from_its_first_to_its_last_sample_and_the_timing_goes_by_the_session()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        var recording = new PlaybackRepository(db);

        (await recording.FindSpanAsync(id, ct)).ShouldBeNull();

        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, SampleFactory.TelemetryBatch(id, 3, anchor: Start));
        (await recording.FindSpanAsync(id, ct)).ShouldBe((Start, Start.AddMilliseconds(40)));

        var session = (await SampleFactory.ReadRecordingAsync(db, id)).SessionId;
        (await recording.FindTimingSpanAsync(session, ct)).ShouldBeNull();

        await new TimingRepository(db).WriteAsync(id, new TimingBatch([], [Snapshot(0, 0.01), Snapshot(1, 30)], [], []), ct);
        (await recording.FindTimingSpanAsync(session, ct)).ShouldBe((Start.AddSeconds(0.01), Start.AddSeconds(30)));
        (await recording.FindSpanAsync(id, ct)).ShouldBe((Start, Start.AddMilliseconds(40)));

        await db.Recordings.Where(one => one.Id == id).ExecuteUpdateAsync(set => set.SetProperty(one => one.ClockAhead, TimeSpan.FromSeconds(4)), ct);
        (await recording.FindTimingSpanAsync(session, ct)).ShouldBe((Start.AddSeconds(-3.99), Start.AddSeconds(26)));
    }

    private static TimingSnapshot Snapshot(int number, double seconds) => new()
    {
        SnapshotNumber = number,
        CapturedAtUtc = Start.AddSeconds(seconds),
        SectorStarts = [],
        SectorYellows = [],
        Cars = [],
    };
}
