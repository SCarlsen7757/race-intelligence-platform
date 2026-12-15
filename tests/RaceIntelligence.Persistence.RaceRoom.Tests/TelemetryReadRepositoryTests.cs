using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class TelemetryReadRepositoryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task count_and_projection_share_a_snapshot_during_ingestion()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");

        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateSessionAsync(db);
        var writer = new NpgsqlTelemetryWriter(fixture.DataSource);
        var repository = new TelemetryReadRepository(db);
        var channel = RaceRoomChannels.ByName["camberFl"];
        await writer.WriteAsync(id, SampleFactory.TelemetryBatch(id, 1));

        await using (var snapshot = await repository.BeginReadAsync())
        {
            var counts = await repository.CountForLapsAsync(id, [1]);
            counts[1].ShouldBe(1);

            // COPY commits on a different connection after the snapshot is established.
            await writer.WriteAsync(id, SampleFactory.TelemetryBatch(id, 1, startSequence: 1));
            var rows = await repository.ListForLapsAsync(id, [1], [channel]);
            var row = rows.ShouldHaveSingleItem();
            row.Sample.SequenceNumber.ShouldBe(0);
            row.Channels.ShouldNotBeNull()["camberFl"].ShouldBe(-0.06f);
            await snapshot.CommitAsync();
        }

        var current = await repository.ListForLapsAsync(id, [1], []);
        current.Select(row => row.Sample.SequenceNumber).ShouldBe([0L, 1L]);
        current.ShouldAllBe(row => row.Channels == null);
    }
}
