using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.SetUploadPermission;

[Collection(IdentityPostgresCollection.Name)]
public sealed class SetUploadPermissionTests(IdentityPostgresFixture fixture)
{
    private static Task<HttpResponseMessage> SetAsync(AdminClient admin, Guid person, string sim, bool? allowed) =>
        admin.SendAsync(HttpMethod.Put, $"/api/v1/people/{person}/uploads/{sim}", new { allowed });

    [Fact]
    public async Task Nobody_may_upload_until_an_admin_says_so()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("New driver");
        (await admin.GetPersonAsync(id)).UploadSims.ShouldBeEmpty();

        // Twice, because the portal may repeat a request that got no answer.
        (await SetAsync(admin, id, "RaceRoom", true)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SetAsync(admin, id, "raceroom", true)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetPersonAsync(id)).UploadSims.ShouldBe(["raceroom"]);

        (await SetAsync(admin, id, "raceroom", false)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.GetPersonAsync(id)).UploadSims.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_needs_an_answer_and_an_existing_person()
    {
        var admin = fixture.Admin();
        var id = await admin.CreatePersonAsync("Undecided");

        (await SetAsync(admin, id, "raceroom", null)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await SetAsync(admin, Guid.NewGuid(), "raceroom", true)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
