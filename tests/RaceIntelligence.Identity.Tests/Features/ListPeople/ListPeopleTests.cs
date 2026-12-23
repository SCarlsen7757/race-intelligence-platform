using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.ListPeople;

[Collection(IdentityPostgresCollection.Name)]
public sealed class ListPeopleTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task The_people_list_includes_the_created_person()
    {
        var client = fixture.Admin();

        var name = $"Listed {AdminClient.Unique()}";
        var id = await client.CreatePersonAsync(name);
        using var response = await client.SendAsync(HttpMethod.Get, "/api/v1/people");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var people = await response.Content.ReadFromJsonAsync<List<PersonPayload>>(TestContext.Current.CancellationToken);
        people.ShouldNotBeNull();
        people.ShouldContain(person => person.Id == id && person.DisplayName == name);
    }
}
