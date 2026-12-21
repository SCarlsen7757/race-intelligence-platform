using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.Identity.ListAliases;

[Collection(AspireAppCollection.Name)]
public sealed class ListAliasesTests(AspireAppFixture fixture)
{
    /// <summary>
    /// The half of the unmapped worklist this service can answer, scoped to one simulator — the
    /// other simulator's claims must not appear in it, or the diff on the far side is against the
    /// wrong set.
    /// </summary>
    [Fact]
    public async Task Claimed_identities_are_listed_for_one_simulator_only()
    {
        var client = IdentityTestClient.For(fixture);

        var suffix = IdentityTestClient.Unique();
        var raceroom = $"raceroom-{suffix}";
        var id = await client.CreatePersonAsync($"Listed {suffix}");

        await client.SendAsync(
            HttpMethod.Post, $"/api/v1/people/{id}/aliases", new { simKey = raceroom, simDriverId = "4242" });
        await client.SendAsync(
            HttpMethod.Post, $"/api/v1/people/{id}/aliases", new { simKey = $"iracing-{suffix}", simDriverId = "881109" });

        using var response = await client.SendAsync(HttpMethod.Get, $"/api/v1/aliases?simKey={raceroom}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var claimed = await response.Content.ReadFromJsonAsync<List<AliasPayload>>();
        claimed.ShouldNotBeNull();
        claimed.Select(a => a.SimDriverId).ShouldBe(["4242"]);
    }
}
