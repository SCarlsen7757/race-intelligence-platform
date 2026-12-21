using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.Identity.CreateAlias;

[Collection(AspireAppCollection.Name)]
public sealed class CreateAliasTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task A_claim_is_recorded_against_the_person_who_made_it()
    {
        var client = IdentityTestClient.For(fixture);

        var suffix = IdentityTestClient.Unique();
        var id = await client.CreatePersonAsync($"Claimant {suffix}");

        using var response = await client.SendAsync(
            HttpMethod.Post,
            $"/api/v1/people/{id}/aliases",
            new { simKey = $"raceroom-{suffix}", simDriverId = "4242" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var person = await response.Content.ReadFromJsonAsync<PersonPayload>();
        person.ShouldNotBeNull();
        person.Aliases.Single().SimDriverId.ShouldBe("4242");
    }

    /// <summary>
    /// The one status code worth arguing about. A second claim on the same simulator identity is a
    /// conflict rather than an overwrite: the earlier assertion is a human's, and silently
    /// reassigning it would rewrite that on the strength of a later request with no record.
    /// </summary>
    [Fact]
    public async Task Claiming_an_identity_someone_else_holds_is_a_conflict()
    {
        var client = IdentityTestClient.For(fixture);

        var suffix = IdentityTestClient.Unique();
        var sim = $"raceroom-{suffix}";
        var first = await client.CreatePersonAsync($"First {suffix}");
        var second = await client.CreatePersonAsync($"Second {suffix}");

        var claim = new { simKey = sim, simDriverId = "4242" };

        (await client.SendAsync(HttpMethod.Post, $"/api/v1/people/{first}/aliases", claim))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        using var conflict = await client.SendAsync(HttpMethod.Post, $"/api/v1/people/{second}/aliases", claim);

        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Claiming_for_a_person_who_does_not_exist_is_a_404()
    {
        var client = IdentityTestClient.For(fixture);

        using var response = await client.SendAsync(
            HttpMethod.Post,
            $"/api/v1/people/{Guid.CreateVersion7()}/aliases",
            new { simKey = $"raceroom-{IdentityTestClient.Unique()}", simDriverId = "4242" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_claim_needs_both_halves_of_the_identity()
    {
        var client = IdentityTestClient.For(fixture);

        var id = await client.CreatePersonAsync($"Incomplete {IdentityTestClient.Unique()}");

        (await client.SendAsync(
            HttpMethod.Post, $"/api/v1/people/{id}/aliases", new { simKey = "", simDriverId = "4242" }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await client.SendAsync(
            HttpMethod.Post, $"/api/v1/people/{id}/aliases", new { simKey = "raceroom", simDriverId = "" }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
