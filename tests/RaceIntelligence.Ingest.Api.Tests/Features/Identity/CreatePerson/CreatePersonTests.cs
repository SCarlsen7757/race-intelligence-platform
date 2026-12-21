using System.Net;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.Identity.CreatePerson;

[Collection(AspireAppCollection.Name)]
public sealed class CreatePersonTests(AspireAppFixture fixture)
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_person_needs_a_name(string displayName)
    {
        var client = IdentityTestClient.For(fixture);

        using var response = await client.SendAsync(HttpMethod.Post, "/api/v1/people", new { displayName });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
