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
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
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

    [Fact]
    public async Task Missing_and_oversized_laps_are_reported_instead_of_read()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, SampleFactory.TelemetryBatch(id, 3));

        (await ReadAsync(db, id, [1, 7, 8], [])).ShouldBeOfType<LapsNotSampled>().LapNumbers.ShouldBe([7, 8]);
        (await ReadAsync(db, id, [1], [], maxSamplesPerLap: 2)).ShouldBe(new LapTooLarge(1, 3));
    }

    [Fact]
    public async Task A_trend_has_a_sample_and_the_highest_values_of_every_step()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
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

    [Fact]
    public async Task A_trend_is_empty_without_telemetry()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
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
