using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests;

[Collection(IdentityPostgresCollection.Name)]
public sealed class ResetPasswordTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task A_locked_out_admin_gets_in_with_the_printed_password_only()
    {
        fixture.SkipIfUnavailable();
        await using var app = await fixture.StartAppAsync();
        await app.CreateFirstAdminAsync();
        var browser = app.CreateBrowser();
        for (var i = 0; i < 5; i++)
        {
            await SignInAsync(browser, "wrong");
        }

        var output = new StringWriter();
        (await ResetPasswordCommand.RunAsync(app.Services, IdentityApp.AdminName, output)).ShouldBe(0);

        (await SignInAsync(browser, app.AdminPassword)).ShouldBe(HttpStatusCode.Unauthorized);
        (await SignInAsync(browser, output.ToString().Trim().Split(' ')[^1])).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_unknown_name_changes_nothing()
    {
        var output = new StringWriter();

        (await ResetPasswordCommand.RunAsync(fixture.App().Services, "nobody", output)).ShouldBe(1);

        output.ToString().ShouldContain("no admin named 'nobody'");
    }

    private static async Task<HttpStatusCode> SignInAsync(HttpClient browser, string password)
    {
        using var response = await browser.PostAsJsonAsync("/api/v1/sign-in", new { userName = IdentityApp.AdminName, password });
        return response.StatusCode;
    }
}
