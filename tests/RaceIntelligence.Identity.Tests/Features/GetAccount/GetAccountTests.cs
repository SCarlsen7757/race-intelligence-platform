using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.GetAccount;

[Collection(IdentityPostgresCollection.Name)]
public sealed class GetAccountTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task A_new_portal_asks_for_its_first_admin()
    {
        fixture.SkipIfUnavailable();
        await using var app = await fixture.StartAppAsync();

        (await app.CreateBrowser().GetFromJsonAsync<AccountPayload>("/api/v1/account"))
            .ShouldBe(new AccountPayload(null, NeedsSetup: true));
    }

    [Fact]
    public async Task A_portal_with_an_admin_asks_for_a_login()
    {
        (await fixture.App().CreateBrowser().GetFromJsonAsync<AccountPayload>("/api/v1/account"))
            .ShouldBe(new AccountPayload(null, NeedsSetup: false));
    }
}
