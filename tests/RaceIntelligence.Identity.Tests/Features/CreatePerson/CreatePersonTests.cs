using System.Net;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.CreatePerson;

[Collection(IdentityPostgresCollection.Name)]
public sealed class CreatePersonTests(IdentityPostgresFixture fixture)
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_person_needs_a_name(string displayName)
    {
        var client = fixture.Admin();

        using var response = await client.SendAsync(HttpMethod.Post, "/admin/api/v1/people", new { displayName });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
