using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class TelemetryReadRepositoryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task A_lap_has_a_list_for_each_channel_that_was_reported()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // Two samples on the lap out of the pits, which is lap 0, and three on the next.
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, 5)
            .Select(reading => reading with
            {
                Sample = reading.Sample with
                {
                    LapNumber = reading.Sample.SequenceNumber < 2 ? 0 : 1,
                    CamberFl = reading.Sample.SequenceNumber == 3 ? null : reading.Sample.SequenceNumber,
                },
            })]);

        var laps = (await ReadAsync(db, id, [0, 1], ["camberFl", "tyreWearRr"])).ShouldBeOfType<LapsRead>().Laps;

        laps.Select(lap => (lap.LapNumber, lap.SampleCount)).ShouldBe([(0, 2), (1, 3)]);
        laps.ShouldAllBe(lap => lap.Channels.Count == 1, "nobody reported the wear of that tyre");
        laps[0].Channels["camberFl"].ShouldBe([0f, 1f]);
        laps[1].Channels["camberFl"].ShouldBe([2f, null, 4f]);
    }

    /// <summary>A page asks for some channels of a lap first and for the others later, and puts them together.</summary>
    [Fact]
    public async Task Samples_with_one_number_are_in_the_order_of_their_time_whatever_is_read()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // Each number twice, and the last is stored first.
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, 60)
            .Select((reading, i) => reading with { Sample = reading.Sample with { SequenceNumber = i / 2, CamberFl = i, CamberFr = i } })
            .Reverse()]);

        var first = (await ReadAsync(db, id, [1], ["camberFl"])).ShouldBeOfType<LapsRead>().Laps.ShouldHaveSingleItem();
        var later = (await ReadAsync(db, id, [1], ["camberFr", "speed"])).ShouldBeOfType<LapsRead>().Laps.ShouldHaveSingleItem();

        object?[] inOrder = [.. Enumerable.Range(0, 60).Select(i => (object?)(float)i)];
        first.Channels["camberFl"].ShouldBe(inOrder);
        later.Channels["camberFr"].ShouldBe(inOrder);
    }

    [Fact]
    public async Task Missing_and_oversized_laps_are_reported_instead_of_read()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, SampleFactory.TelemetryBatch(id, 3));

        (await ReadAsync(db, id, [1, 7, 8], [])).ShouldBeOfType<LapsNotSampled>().LapNumbers.ShouldBe([7, 8]);
        (await ReadAsync(db, id, [1], [], maxSamplesPerLap: 2)).ShouldBe(new LapTooLarge(1, 3));
    }

    [Fact]
    public async Task Some_of_the_samples_come_in_runs_and_as_often_on_every_lap()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // Lap 1 has 60 samples, lap 2 has 3, and lap 3 has 37.
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, 100)
            .Select(reading => reading with
            {
                Sample = reading.Sample with
                {
                    LapNumber = reading.Sample.SequenceNumber switch { < 60 => 1, < 63 => 2, _ => 3 },
                    CamberFl = reading.Sample.SequenceNumber,
                },
            })]);

        var laps = (await ReadSomeAsync(3)).ShouldBeOfType<LapsRead>().Laps;

        laps.Select(lap => (lap.LapNumber, lap.SampleCount)).ShouldBe([(3, 12), (1, 16), (2, 0)]);
        laps[0].Channels["camberFl"].ShouldBe([.. Run(72), .. Run(96, 4)]);
        laps[1].Channels["camberFl"].ShouldBe([.. Run(16), .. Run(40)], "it does not begin where the other lap does");
        laps[2].Channels.ShouldBeEmpty("a short lap can fall between two runs, and is not a missing one");

        (await ReadSomeAsync(1)).ShouldBeOfType<LapsRead>().Laps.Sum(lap => lap.SampleCount).ShouldBe(100);
        (await ReadAtMostAsync(3, 27, [])).ShouldBe(new TooManySamples(28));
        (await ReadSomeAsync(3, 1, 4)).ShouldBeOfType<LapsNotSampled>().LapNumbers.ShouldBe([4]);

        static IEnumerable<object?> Run(int first, int count = 8) => Enumerable.Range(first, count).Select(value => (object?)(float)value);

        async Task<object?> ReadSomeAsync(int every, params int[] laps) => await ReadAtMostAsync(every, 100, laps);

        async Task<object?> ReadAtMostAsync(int every, int maxSamples, int[] laps) =>
            (await new TelemetryReadRepository(db).ReadSomeOfLapsAsync(
                id, laps.Length == 0 ? [3, 1, 2] : laps, ["camberFl"], every, maxSamples, TestContext.Current.CancellationToken)).Value;
    }

    [Fact]
    public async Task A_trend_has_a_sample_and_the_highest_values_of_every_step()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // 60 samples on lap 1 and 40 on lap 2. The brake is warmest between two of the samples that are read.
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, 100)
            .Select(reading => reading with
            {
                Sample = reading.Sample with
                {
                    LapNumber = reading.Sample.SequenceNumber < 60 ? 1 : 2,
                    FuelLeft = 100 - reading.Sample.SequenceNumber,
                    BrakeTempFl = reading.Sample.SequenceNumber == 33 ? 900 : 400,
                },
            })]);

        var trend = await new TelemetryReadRepository(db).ReadTrendAsync(
            id, ["fuelLeft", "tyreWearRr"], ["brakeTempFl"], 4, TestContext.Current.CancellationToken);

        // Four steps of 25 samples, and the one with the line in it is two.
        trend.LapNumbers.ShouldBe([1, 1, 1, 2, 2]);
        trend.Channels.Keys.ShouldBe(["fuelLeft", "brakeTempFl"], "nobody reported the wear of that tyre");
        trend.Channels["fuelLeft"].ShouldBe([76f, 51f, 41f, 26f, 1f]);
        trend.Channels["brakeTempFl"].ShouldBe([400f, 900f, 400f, 400f, 400f]);
    }

    [Theory]
    [InlineData(4, new[] { 1, 1, 1, 2, 2 }, new[] { 24, 49, 59, 74, 99 })]
    [InlineData(1, new[] { 1, 2 }, new[] { 59, 99 })]
    public async Task A_trend_goes_by_the_order_of_the_samples_when_the_clock_is_set_back(int steps, int[] laps, int[] samples)
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // After every ten samples the clock goes back by a minute, so the last sample of most steps is not the latest one.
        // Every other sample has the time of the one before it.
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, 100)
            .Select(reading => reading with
            {
                Sample = reading.Sample with
                {
                    LapNumber = reading.Sample.SequenceNumber < 60 ? 1 : 2,
                    Timestamp = reading.Sample.Timestamp
                        .AddMinutes(-(reading.Sample.SequenceNumber / 10))
                        .AddMilliseconds(-20 * (reading.Sample.SequenceNumber % 2)),
                    FuelLeft = reading.Sample.SequenceNumber,
                },
            })]);

        var trend = await new TelemetryReadRepository(db).ReadTrendAsync(
            id, ["fuelLeft"], [], steps, TestContext.Current.CancellationToken);

        trend.LapNumbers.ShouldBe(laps);
        trend.Channels["fuelLeft"].ShouldBe(samples.Select(sample => (object?)(float)sample));
    }

    [Fact]
    public async Task A_trend_has_every_sample_with_the_last_number_of_a_step()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // Two steps: the first ends with two of the same number, and the second with three.
        long[] numbers = [0, 1, 1, 2, 3, 3, 3];
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, numbers.Length)
            .Zip(numbers, (reading, number) => reading with
            {
                Sample = reading.Sample with { SequenceNumber = number, FuelLeft = 30 - reading.Sample.SequenceNumber },
            })]);

        var trend = await new TelemetryReadRepository(db).ReadTrendAsync(
            id, ["fuelLeft"], [], 2, TestContext.Current.CancellationToken);

        trend.Channels["fuelLeft"].ShouldBe([29f, 28f, 26f, 25f, 24f]);
    }

    [Fact]
    public async Task A_trend_has_the_last_number_of_a_lap_also_where_the_next_one_has_it_again()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // Lap 2 begins with the number that lap 1 ended with, and only that sample knows the oil pressure.
        (int Lap, long Number, float? Pressure, float Brake)[] driven = [(1, 0, null, 900), (1, 1, null, 400), (2, 1, 310, 500), (2, 2, null, 600)];
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, driven.Length)
            .Zip(driven, (reading, sample) => reading with
            {
                Sample = reading.Sample with
                {
                    LapNumber = sample.Lap,
                    SequenceNumber = sample.Number,
                    EngineOilPressureKpa = sample.Pressure,
                    BrakeTempFl = sample.Brake,
                },
            })]);

        var trend = await new TelemetryReadRepository(db).ReadTrendAsync(
            id, ["engineOilPressureKpa"], ["brakeTempFl"], 1, TestContext.Current.CancellationToken);

        trend.LapNumbers.ShouldBe([1, 2, 2]);
        trend.Channels["engineOilPressureKpa"].ShouldBe([null, 310f, null]);
        trend.Channels["brakeTempFl"].ShouldBe([900f, 600f, 600f], "a lap does not have the highest value of another one");
    }

    [Fact]
    public async Task A_trend_is_empty_without_telemetry()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);

        var trend = await new TelemetryReadRepository(db).ReadTrendAsync(
            id, ["fuelLeft"], [], 4, TestContext.Current.CancellationToken);

        trend.LapNumbers.ShouldBeEmpty();
        trend.Channels.ShouldBeEmpty();
    }

    [Fact]
    public void A_name_is_a_channel_a_group_or_unknown()
    {
        var reader = new TelemetryReadRepository(null!);

        reader.ResolveChannelNames("camberFl").ShouldBe(["camberFl"]);
        reader.ResolveChannelNames("suspension").ShouldNotBeNull().ShouldContain("camberFl");
        reader.IsNumber("camberFl").ShouldBeTrue();
        reader.IsNumber("absActive").ShouldBeFalse();
        reader.ResolveChannelNames("camber_fl").ShouldBeNull("a column name is not a channel name");
    }

    private static async Task<object?> ReadAsync(
        RaceRoomDbContext db, Guid id, int[] laps, string[] channels, int maxSamplesPerLap = 100) =>
        (await new TelemetryReadRepository(db).ReadLapsAsync(
            id, laps, channels, maxSamplesPerLap, TestContext.Current.CancellationToken)).Value;
}
