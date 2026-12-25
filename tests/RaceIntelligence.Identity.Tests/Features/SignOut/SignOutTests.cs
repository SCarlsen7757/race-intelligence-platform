using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.SignOut;

[Collection(IdentityPostgresCollection.Name)]
public sealed class SignOutTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task Signing_out_ends_the_login()
    {
        fixture.SkipIfUnavailable();
        await using var app = await fixture.StartAppAsync();
        var browser = await app.CreateFirstAdminAsync();

        using var response = await browser.PostAsync("/api/v1/sign-out", content: null);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await browser.GetAsync("/api/v1/people")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // As after some hours, when the login has ended by itself.
        using var again = await browser.PostAsync("/api/v1/sign-out", content: null);
        again.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }
}
