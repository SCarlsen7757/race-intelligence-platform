using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.GetPerson;

[Collection(IdentityPostgresCollection.Name)]
public sealed class GetPersonTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task A_person_is_created_and_read_back()
    {
        var client = fixture.Admin();

        var name = $"Created {AdminClient.Unique()}";
        var id = await client.CreatePersonAsync(name);

        using var response = await client.SendAsync(HttpMethod.Get, $"/api/v1/people/{id}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var person = await response.Content.ReadFromJsonAsync<PersonPayload>();
        person.ShouldNotBeNull();
        person.DisplayName.ShouldBe(name);
        person.Aliases.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_unknown_person_is_a_404()
    {
        var client = fixture.Admin();

        using var response = await client.SendAsync(HttpMethod.Get, $"/api/v1/people/{Guid.CreateVersion7()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
