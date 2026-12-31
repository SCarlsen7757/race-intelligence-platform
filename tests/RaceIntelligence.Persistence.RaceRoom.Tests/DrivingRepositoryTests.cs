using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class DrivingRepositoryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Pedals_and_gears_are_counted_on_every_lap()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // One sample each. In neutral the gear is 0, and in reverse -1.
        (int Lap, float? Throttle, float? Brake, short? Gear)[] driven =
        [
            (1, 0.5f, 0f, 0),
            (1, 1f, 0f, 2),
            (1, 0.951f, 0.051f, 0),
            (1, 0.951f, 0f, 0),
            (1, 0.95f, 0.05f, 3),
            (1, 0.05f, 0.05f, 3),
            (1, 0f, 1f, 0),
            (1, 0f, 1f, 3),
            (1, 0f, 1f, 3),
            (1, 0.5f, 1f, 3),
            // The change from the third gear ends on the next lap.
            (2, 0f, 1f, 0),
            (2, null, 1f, 1),
            (2, 1f, null, null),
            (2, null, null, 0),
            (2, null, null, 2),
            (2, null, null, -1),
            (2, null, null, 0),
        ];
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, driven.Length)
            .Zip(driven, (reading, sample) => reading with
            {
                Sample = reading.Sample with
                {
                    LapNumber = sample.Lap,
                    Throttle = sample.Throttle,
                    Brake = sample.Brake,
                    Gear = sample.Gear,
                },
            })]);

        var laps = await new DrivingRepository(db).ListPedalsAndGearsAsync(id, 5, 95, TestContext.Current.CancellationToken);

        laps.Select(lap => lap with { Gears = [] }).ShouldBe(
        [
            new(1, WithPedals: 10, FullThrottle: 3, Braking: 5, NoPedals: 1, BothPedals: 2, []),
            new(2, WithPedals: 1, FullThrottle: 0, Braking: 1, NoPedals: 0, BothPedals: 0, []),
        ]);
        laps[0].Gears.ShouldBe([0, 3, 6]);
        laps[1].Gears.ShouldBe([1, 1, 1]);
    }

    /// <remarks>
    /// The time limit is what fails when the query goes back through the neutral again for every sample in it. That is
    /// twenty billion steps here, which takes minutes even when all of it is in memory. Going through it once takes less
    /// than a hundredth of the limit.
    /// </remarks>
    [Fact]
    public async Task A_long_stand_in_neutral_is_in_the_gear_before_it_and_is_only_gone_through_once()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // Almost an hour at 60 samples a second: in gear on the first and the last ten samples, and never on the second lap.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO telemetry_samples
                (recording_id, timestamp, sequence_number, simulation_time, lap_number, sector, speed, steering, engine_rpm, fuel_left, gear)
            SELECT {id}, now() + i * interval '16 milliseconds', i, i / 60.0, 1 + i / 80000, 1, 0, 0, 0, 0,
                CASE WHEN i < 10 THEN 3 WHEN i >= 199990 THEN 1 ELSE 0 END
            FROM generate_series(0, 199999) AS i
            """,
            TestContext.Current.CancellationToken);
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(30));

        var laps = await new DrivingRepository(db).ListPedalsAndGearsAsync(id, 5, 95, TestContext.Current.CancellationToken);

        laps.Select(lap => lap.LapNumber).ShouldBe([1, 2, 3]);
        laps[0].Gears.ShouldBe([0, 0, 80000]);
        laps[1].Gears.ShouldBe([0, 0, 80000]);
        laps[2].Gears.ShouldBe([10, 0, 39990]);
    }

    [Fact]
    public async Task The_gear_before_is_found_whatever_the_gears_and_the_sample_numbers_are()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // Nothing is known before the first gear. The numbers end at the highest one there is.
        short?[] gears = [0, 0, 14, 0, null, 0, 300, 0, short.MinValue, 0, 2, 0];
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory
            .TelemetryBatch(id, gears.Length, anchor: DateTimeOffset.UtcNow)
            .Zip(gears, (reading, gear) => reading with
            {
                Sample = reading.Sample with
                {
                    SequenceNumber = long.MaxValue - gears.Length + 1 + reading.Sample.SequenceNumber,
                    Gear = gear,
                },
            })]);

        var lap = (await new DrivingRepository(db).ListPedalsAndGearsAsync(id, 5, 95, TestContext.Current.CancellationToken))
            .ShouldHaveSingleItem();

        lap.WithPedals.ShouldBe(12);
        lap.Gears.Count.ShouldBe(300);
        (lap.Gears[14 - 1], lap.Gears[300 - 1], lap.Gears[2 - 1], lap.Gears.Sum()).ShouldBe((2, 2, 2, 6));
    }

    [Fact]
    public async Task Two_samples_with_the_same_number_are_each_in_their_own_gear()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // The second of the two is a lower gear, and then one that is not known.
        (long Number, short? Gear)[] driven = [(7, 5), (7, 2), (8, 0), (9, 4), (9, null), (10, 0), (11, 1)];
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, driven.Length)
            .Zip(driven, (reading, sample) => reading with
            {
                Sample = reading.Sample with { SequenceNumber = sample.Number, Gear = sample.Gear },
            })]);

        var lap = (await new DrivingRepository(db).ListPedalsAndGearsAsync(id, 5, 95, TestContext.Current.CancellationToken))
            .ShouldHaveSingleItem();

        lap.Gears.ShouldBe([1, 2, 0, 1, 1]);
    }

    [Theory]
    [InlineData(5, 95)]
    [InlineData(30, 70)]
    public async Task A_pedal_at_the_limit_is_not_past_it(double pressed, double full)
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, 2)
            .Select((reading, i) => reading with
            {
                Sample = reading.Sample with
                {
                    Throttle = (float)((i == 0 ? pressed : full) / 100),
                    Brake = (float)(pressed / 100),
                },
            })]);

        var lap = (await new DrivingRepository(db).ListPedalsAndGearsAsync(id, pressed, full, TestContext.Current.CancellationToken))
            .ShouldHaveSingleItem();

        (lap.FullThrottle, lap.Braking, lap.NoPedals, lap.BothPedals).ShouldBe((0, 0, 1, 0));
    }

    [Fact]
    public async Task A_recording_without_telemetry_has_no_laps()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);

        (await new DrivingRepository(db).ListPedalsAndGearsAsync(id, 5, 95, TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }
}
