using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class GameVersionRepositoryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Resolving_the_same_identity_twice_yields_one_version_row()
    {
        await using var db = fixture.CreateContext();
        var identity = SampleFactory.UniqueGameVersion();
        var repo = new GameVersionRepository(db);

        var version1 = await repo.ResolveOrCreateAsync(identity);
        var version2 = await repo.ResolveOrCreateAsync(identity);

        version1.Id.ShouldBe(version2.Id);
        (await db.GameVersions.CountAsync(v => v.ConnectorVersion == identity.ConnectorVersion)).ShouldBe(1);
    }

    [Fact]
    public async Task Changing_only_the_connector_version_records_a_second_version_row()
    {
        await using var db = fixture.CreateContext();
        var identity = SampleFactory.UniqueGameVersion(SampleFactory.Unique("connector"));
        var repo = new GameVersionRepository(db);

        var version1 = await repo.ResolveOrCreateAsync(identity);

        var updatedIdentity = identity with { ConnectorVersion = identity.ConnectorVersion + "-next" };
        var version2 = await repo.ResolveOrCreateAsync(updatedIdentity);

        version1.Id.ShouldNotBe(version2.Id, "a new connector version must be recorded as a new game_versions row");

        (await db.GameVersions.CountAsync(v => v.ConnectorVersion == identity.ConnectorVersion)).ShouldBe(1);
        (await db.GameVersions.CountAsync(v => v.ConnectorVersion == updatedIdentity.ConnectorVersion)).ShouldBe(1);
    }
}
