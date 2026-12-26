using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.ListSims;

[Collection(IdentityPostgresCollection.Name)]
public sealed class ListSimsTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task Anyone_can_ask_which_simulators_there_are()
    {
        using var client = fixture.App().CreateClient();

        (await client.GetFromJsonAsync<List<Sim>>("/sims")).ShouldBe([new Sim("raceroom", "RaceRoom")]);
    }

    private sealed record Sim(string Key, string Name);
}
