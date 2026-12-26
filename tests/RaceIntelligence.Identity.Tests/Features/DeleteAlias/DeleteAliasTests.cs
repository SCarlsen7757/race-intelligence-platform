using System.Net;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.DeleteAlias;

[Collection(IdentityPostgresCollection.Name)]
public sealed class DeleteAliasTests(IdentityPostgresFixture fixture)
{
    /// <summary>Releasing a claim frees the identity, or a mis-assertion would be permanent.</summary>
    [Fact]
    public async Task A_released_identity_can_be_claimed_by_someone_else()
    {
        var client = fixture.Admin();

        var suffix = AdminClient.Unique();
        var sim = $"raceroom-{suffix}";
        var wrong = await client.CreatePersonAsync($"Wrong {suffix}");
        var right = await client.CreatePersonAsync($"Right {suffix}");
        var claim = new { simKey = sim, simDriverId = "42/4\\2" };

        await client.SendAsync(HttpMethod.Post, $"/admin/api/v1/people/{wrong}/aliases", claim);

        using var released = await client.SendAsync(HttpMethod.Delete, $"/admin/api/v1/people/{wrong}/aliases?simKey={sim}&simDriverId=42%2F4%5C2");
        released.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var reclaimed = await client.SendAsync(HttpMethod.Post, $"/admin/api/v1/people/{right}/aliases", claim);
        reclaimed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Releasing_a_claim_nobody_made_is_a_404()
    {
        var client = fixture.Admin();

        var id = await client.CreatePersonAsync($"Nothing claimed {AdminClient.Unique()}");

        using var response = await client.SendAsync(HttpMethod.Delete, $"/admin/api/v1/people/{id}/aliases?simKey=raceroom&simDriverId=never-claimed");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
