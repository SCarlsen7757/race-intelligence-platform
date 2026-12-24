using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.RaceRoom.Entities;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>Verifies the composite primary keys on <c>laps</c> and <c>telemetry_samples</c> are actually enforced by Postgres.</summary>
[Collection(PostgresCollection.Name)]
public sealed class CompositePrimaryKeyTests(PostgresFixture fixture)
{
    [Fact]
    public async Task A_second_lap_of_a_car_with_the_same_number_is_rejected()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var session = await SampleFactory.SessionOfAsync(db, await SampleFactory.CreateRecordingAsync(db));

        db.Laps.Add(new Lap { SessionId = session, EntryNumber = 1, LapNumber = 1 });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        db.Laps.Add(new Lap { SessionId = session, EntryNumber = 1, LapNumber = 1 });
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Duplicate_session_timestamp_sequence_number_is_rejected_when_inserted_directly()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);
        var sample = SampleFactory.TelemetrySample(recordingId, sequenceNumber: 7);

        db.TelemetrySamples.Add(TelemetrySample.FromDto(sample));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Same (recording_id, timestamp, sequence_number) key, inserted directly through EF rather
        // than the bulk writer — this path has no ON CONFLICT DO NOTHING, so it must surface the
        // primary key violation rather than silently succeed.
        db.TelemetrySamples.Add(TelemetrySample.FromDto(sample));
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
