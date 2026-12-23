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
    public async Task A_sample_holds_the_channels_asked_for_and_leaves_out_what_was_not_reported()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateSessionAsync(db);
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, SampleFactory.TelemetryBatch(id, 2));

        var laps = (await ReadAsync(db, id, [1], ["camberFl", "tyreWearRr"])).ShouldBeOfType<LapsRead>().Laps;

        var samples = laps.ShouldHaveSingleItem().Samples;
        samples.Select(s => s.SequenceNumber).ShouldBe([0L, 1L]);
        samples[0].Channels.ShouldBe(new Dictionary<string, object> { ["camberFl"] = -0.06f });
    }

    [Fact]
    public async Task Missing_and_oversized_laps_are_reported_instead_of_read()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateSessionAsync(db);
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, SampleFactory.TelemetryBatch(id, 3));

        (await ReadAsync(db, id, [1, 7, 8], [])).ShouldBeOfType<LapsNotSampled>().LapNumbers.ShouldBe([7, 8]);
        (await ReadAsync(db, id, [1], [], maxSamplesPerLap: 2)).ShouldBe(new LapTooLarge(1, 3));
    }

    [Fact]
    public void A_name_is_a_channel_a_group_or_unknown()
    {
        var reader = new TelemetryReadRepository(null!);

        reader.ResolveChannelNames("camberFl").ShouldBe(["camberFl"]);
        reader.ResolveChannelNames("suspension").ShouldNotBeNull().ShouldContain("camberFl");
        reader.ResolveChannelNames("camber_fl").ShouldBeNull("a column name is not a channel name");
    }

    private static async Task<object?> ReadAsync(
        RaceRoomDbContext db, Guid id, int[] laps, string[] channels, int maxSamplesPerLap = 100) =>
        (await new TelemetryReadRepository(db).ReadLapsAsync(
            id, laps, channels, maxSamplesPerLap, TestContext.Current.CancellationToken)).Value;
}
