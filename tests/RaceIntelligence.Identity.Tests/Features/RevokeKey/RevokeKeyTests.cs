using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.RevokeKey;

[Collection(IdentityPostgresCollection.Name)]
public sealed class RevokeKeyTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task A_revoked_key_stays_listed_with_the_time_it_was_first_revoked()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Revoked");
        var key = (await admin.IssueKeyAsync(id)).Key;

        (await admin.SendAsync(HttpMethod.Delete, $"/api/v1/people/{id}/keys/{key.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var revokedAt = (await admin.GetPersonAsync(id)).Keys.Single().RevokedAt.ShouldNotBeNull();

        (await admin.SendAsync(HttpMethod.Delete, $"/api/v1/people/{id}/keys/{key.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetPersonAsync(id)).Keys.Single().RevokedAt.ShouldBe(revokedAt);
    }

    [Fact]
    public async Task Another_persons_key_is_not_found()
    {
        var admin = fixture.Admin();
        var owner = await admin.CreatePersonAsync("Owner");
        var other = await admin.CreatePersonAsync("Other");
        var key = (await admin.IssueKeyAsync(owner)).Key;

        (await admin.SendAsync(HttpMethod.Delete, $"/api/v1/people/{other}/keys/{key.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await admin.GetPersonAsync(owner)).Keys.Single().RevokedAt.ShouldBeNull();
    }
}
