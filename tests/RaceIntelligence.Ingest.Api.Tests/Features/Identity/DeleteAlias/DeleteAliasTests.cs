using System.Net;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.Identity.DeleteAlias;

[Collection(AspireAppCollection.Name)]
public sealed class DeleteAliasTests(AspireAppFixture fixture)
{
    /// <summary>Releasing a claim frees the identity, or a mis-assertion would be permanent.</summary>
    [Fact]
    public async Task A_released_identity_can_be_claimed_by_someone_else()
    {
        var client = IdentityTestClient.For(fixture);

        var suffix = IdentityTestClient.Unique();
        var sim = $"raceroom-{suffix}";
        var wrong = await client.CreatePersonAsync($"Wrong {suffix}");
        var right = await client.CreatePersonAsync($"Right {suffix}");
        var claim = new { simKey = sim, simDriverId = "4242" };

        await client.SendAsync(HttpMethod.Post, $"/api/v1/people/{wrong}/aliases", claim);

        using var released = await client.SendAsync(HttpMethod.Delete, $"/api/v1/people/{wrong}/aliases/{sim}/4242");
        released.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var reclaimed = await client.SendAsync(HttpMethod.Post, $"/api/v1/people/{right}/aliases", claim);
        reclaimed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Releasing_a_claim_nobody_made_is_a_404()
    {
        var client = IdentityTestClient.For(fixture);

        var id = await client.CreatePersonAsync($"Nothing claimed {IdentityTestClient.Unique()}");

        using var response = await client.SendAsync(HttpMethod.Delete, $"/api/v1/people/{id}/aliases/raceroom/never-claimed");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
