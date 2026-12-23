using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.UpdatePerson;

[Collection(IdentityPostgresCollection.Name)]
public sealed class UpdatePersonTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task A_person_can_be_renamed()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Before");

        using var response = await admin.SendAsync(HttpMethod.Patch, $"/api/v1/people/{id}", new { displayName = " After " });

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetPersonAsync(id)).DisplayName.ShouldBe("After");
    }

    [Fact]
    public async Task A_name_cannot_be_blank_and_the_person_must_exist()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Kept");

        (await admin.SendAsync(HttpMethod.Patch, $"/api/v1/people/{id}", new { displayName = " " }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.SendAsync(HttpMethod.Patch, $"/api/v1/people/{Guid.NewGuid()}", new { displayName = "Nobody" }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
