using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.ResolveKey;

[Collection(IdentityPostgresCollection.Name)]
public sealed class ResolveKeyTests(IdentityPostgresFixture fixture)
{
    private async Task<ResolveKeyResponse> ResolveAsync(string key)
    {
        using var response = await fixture.App().CreateService().PostAsJsonAsync(
            "/service/v1/keys/resolve", new ResolveKeyRequest(CollectorKeyFormat.Digest(key)));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ResolveKeyResponse>()).ShouldNotBeNull();
    }

    [Fact]
    public async Task An_issued_key_resolves_to_its_owner_and_what_they_may_do()
    {
        var admin = fixture.Admin();
        var account = AdminClient.Unique();
        var id = await admin.CreatePersonAsync("Resolved");
        var issued = await admin.IssueKeyAsync(id, "Laptop");
        await admin.SendAsync(HttpMethod.Put, $"/api/v1/people/{id}/uploads/raceroom", new { allowed = true });
        await admin.SendAsync(HttpMethod.Post, $"/api/v1/people/{id}/aliases", new { simKey = "raceroom", simDriverId = account });

        var answer = await ResolveAsync(issued.Secret);

        answer.Accepted.ShouldBeTrue();
        var owner = answer.Owner.ShouldNotBeNull();
        (owner.PersonId, owner.KeyId, owner.Name, owner.KeyLabel).ShouldBe((id, issued.Key.Id, "Resolved", "Laptop"));
        owner.UploadSims.ShouldBe(["raceroom"]);
        owner.Accounts.ShouldBe([new SimAccount("raceroom", account)]);
    }

    [Fact]
    public async Task An_unknown_key_and_a_revoked_one_get_the_same_answer()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Cut off");
        var issued = await admin.IssueKeyAsync(id);
        await admin.SendAsync(HttpMethod.Delete, $"/api/v1/people/{id}/keys/{issued.Key.Id}");

        var refused = new ResolveKeyResponse { Accepted = false };
        (await ResolveAsync(issued.Secret)).ShouldBe(refused);
        (await ResolveAsync(CollectorKeyFormat.Create())).ShouldBe(refused);
    }
}
