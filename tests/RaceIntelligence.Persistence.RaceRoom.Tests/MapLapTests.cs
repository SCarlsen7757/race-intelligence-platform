using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>Which lap a circuit is drawn from.</summary>
[Collection(PostgresCollection.Name)]
public sealed class MapLapTests(PostgresFixture fixture)
{
    [Fact]
    public async Task It_is_the_fastest_valid_lap_of_the_session_itself()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var layout = await LayoutAsync(db);
        await DriveAsync(db, layout, true, (1, 80, true));
        var id = await DriveAsync(db, layout, true, (1, null, true), (2, 95, true), (3, 90, true), (4, 85, false));

        (await FindAsync(db, id)).ShouldBe(new DrivenLap(id, 3));
    }

    [Fact]
    public async Task Another_session_on_the_layout_can_have_it()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var layout = await LayoutAsync(db);
        var old = await DriveAsync(db, layout, false, (1, 90, true));
        (await FindAsync(db, old)).ShouldBeNull();

        var cut = await DriveAsync(db, layout, true, (1, 80, false));
        (await FindAsync(db, old)).ShouldBe(new DrivenLap(cut, 1));

        var valid = await DriveAsync(db, layout, true, (1, 90, true));
        (await FindAsync(db, old)).ShouldBe(new DrivenLap(valid, 1));
        (await FindAsync(db, cut)).ShouldBe(new DrivenLap(valid, 1));
    }

    [Fact]
    public async Task A_lap_that_was_only_recorded_in_part_is_not_used()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var layout = await LayoutAsync(db);
        var id = await DriveAsync(db, layout, true, (2, 90, true));
        var late = await DriveAsync(db, layout, true, from: 0.5f, (1, 80, true));

        (await FindAsync(db, late)).ShouldBe(new DrivenLap(id, 2));
    }

    [Fact]
    public async Task A_few_samples_from_the_lap_beside_it_do_not_make_a_lap_whole()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var id = await DriveAsync(db, null, true, from: 0.06f, (1, 80, true));
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id,
            [.. Enumerable.Range(0, 10).Select(i => Reading(id, 1, 1000 + i, 0.001f * i, hasPositions: true))]);

        (await FindAsync(db, id)).ShouldBeNull();
    }

    [Fact]
    public async Task A_lap_that_is_too_long_to_be_read_is_not_used()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var id = await DriveAsync(db, null, true, (1, 90, true));

        (await FindAsync(db, id, mostSamples: Samples)).ShouldBe(new DrivenLap(id, 1));
        (await FindAsync(db, id, mostSamples: Samples - 1)).ShouldBeNull();
    }

    [Fact]
    public async Task A_session_without_a_known_layout_only_has_its_own_laps()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        await DriveAsync(db, null, true, (1, 90, true));
        var old = await DriveAsync(db, null, false, (1, 90, true));
        var recorded = await DriveAsync(db, null, true, (1, 95, true));

        (await FindAsync(db, old)).ShouldBeNull();
        (await FindAsync(db, recorded)).ShouldBe(new DrivenLap(recorded, 1));
        (await FindAsync(db, Guid.NewGuid())).ShouldBeNull();
    }

    /// <summary>Of a whole lap.</summary>
    private const int Samples = 400;

    private static Task<DrivenLap?> FindAsync(RaceRoomDbContext db, Guid id, int mostSamples = Samples) =>
        new CircuitRepository(db).FindLapWithPositionsAsync(id, mostSamples, TestContext.Current.CancellationToken);

    private static RaceRoomReading Reading(Guid id, int lap, int sequence, float place, bool hasPositions) =>
        new(SampleFactory.TelemetrySample(id, sequence) with
        {
            LapNumber = lap,
            TrackPositionFraction = place,
            WorldPositionX = hasPositions ? 12 : null,
        });

    private static async Task<Guid> LayoutAsync(RaceRoomDbContext db)
    {
        var layout = new TrackLayout
        {
            Id = Guid.CreateVersion7(),
            Track = new Track { Id = Guid.CreateVersion7(), Name = SampleFactory.Unique("track") },
            Name = "Grand Prix",
            LengthMeters = 5807,
        };
        db.TrackLayouts.Add(layout);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return layout.Id;
    }

    private Task<Guid> DriveAsync(
        RaceRoomDbContext db, Guid? layout, bool hasPositions, params (int Number, double? Seconds, bool IsValid)[] laps) =>
        DriveAsync(db, layout, hasPositions, from: 0, laps);

    /// <summary>Recorded from a place on each lap until its end.</summary>
    private async Task<Guid> DriveAsync(
        RaceRoomDbContext db, Guid? layout, bool hasPositions, float from, params (int Number, double? Seconds, bool IsValid)[] laps)
    {
        var id = await SampleFactory.CreateRecordingAsync(db);
        var session = await SampleFactory.SessionOfAsync(db, id);
        (await db.Sessions.FindAsync([session], TestContext.Current.CancellationToken))!.TrackLayoutId = layout;
        db.Laps.AddRange(laps.Select(lap => new Lap
        {
            SessionId = session,
            EntryNumber = 1,
            RecordingId = id,
            LapNumber = lap.Number,
            LapTime = lap.Seconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
            IsValid = lap.IsValid,
        }));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var places = Enumerable.Range(0, Samples).Select(i => (i + 0.5f) / Samples).Where(place => place >= from).ToArray();
        var samples = laps.SelectMany(lap => places.Select((place, i) =>
            Reading(id, lap.Number, lap.Number * places.Length + i, place, hasPositions)));
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. samples]);
        return id;
    }
}
