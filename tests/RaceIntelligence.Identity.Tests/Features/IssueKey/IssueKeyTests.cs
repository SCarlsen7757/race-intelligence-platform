using System.Net;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.IssueKey;

[Collection(IdentityPostgresCollection.Name)]
public sealed class IssueKeyTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task A_key_is_shown_once_and_stored_only_as_a_digest()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Key owner");

        var issued = await admin.IssueKeyAsync(id, "Kevin Magnussen");

        issued.Secret.ShouldStartWith("rik_");
        issued.Secret.Length.ShouldBeGreaterThan(40);

        using var listed = await admin.SendAsync(HttpMethod.Get, $"/admin/api/v1/people/{id}");
        var body = await listed.Content.ReadAsStringAsync();
        body.ShouldContain("Kevin Magnussen");
        body.ShouldNotContain(issued.Secret);
        body.ShouldNotContain("digest");
    }

    [Fact]
    public async Task A_key_needs_a_label_and_an_owner()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Unlabelled");

        (await admin.SendAsync(HttpMethod.Post, $"/admin/api/v1/people/{id}/keys", new { label = " " }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.SendAsync(HttpMethod.Post, $"/admin/api/v1/people/{Guid.NewGuid()}/keys", new { label = "PC" }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
