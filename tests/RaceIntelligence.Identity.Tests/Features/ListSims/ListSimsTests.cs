using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.ListSims;

[Collection(IdentityPostgresCollection.Name)]
public sealed class ListSimsTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task The_configured_simulators_are_offered()
    {
        using var response = await fixture.Admin().SendAsync(HttpMethod.Get, "/api/v1/sims");

        (await response.Content.ReadFromJsonAsync<List<Sim>>()).ShouldBe([new Sim("raceroom", "RaceRoom")]);
    }

    private sealed record Sim(string Key, string Name);
}
