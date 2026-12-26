using System.Net;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.SignIn;

[Collection(IdentityPostgresCollection.Name)]
public sealed class SignInTests(IdentityPostgresFixture fixture)
{
    private static async Task<HttpStatusCode> SignInAsync(HttpClient browser, string userName, string password)
    {
        using var response = await browser.PostAsJsonAsync("/admin/api/v1/sign-in", new { userName, password });
        return response.StatusCode;
    }

    [Fact]
    public async Task An_admin_signs_in_and_can_use_the_portal()
    {
        await using var app = await fixture.StartAppAsync();
        await app.CreateFirstAdminAsync();
        var browser = app.CreateBrowser();

        (await SignInAsync(browser, IdentityApp.AdminName, app.AdminPassword)).ShouldBe(HttpStatusCode.OK);

        (await browser.GetAsync("/admin/api/v1/people")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_cookie_cannot_leave_this_site_or_be_read_by_a_script()
    {
        await using var app = await fixture.StartAppAsync();
        await app.CreateFirstAdminAsync();

        using var response = await app.CreateBrowser().PostAsJsonAsync(
            "/admin/api/v1/sign-in", new { userName = IdentityApp.AdminName, password = app.AdminPassword });

        var cookie = response.Headers.GetValues("Set-Cookie").ShouldHaveSingleItem();
        cookie.ShouldStartWith("__Host-");
        cookie.ShouldContain("secure");
        cookie.ShouldContain("httponly");
        cookie.ShouldContain("samesite=strict");
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_name_get_the_same_answer()
    {
        await using var app = await fixture.StartAppAsync();
        await app.CreateFirstAdminAsync();
        var browser = app.CreateBrowser();

        using var wrongPassword = await browser.PostAsJsonAsync("/admin/api/v1/sign-in", new { userName = IdentityApp.AdminName, password = "wrong" });
        using var unknownName = await browser.PostAsJsonAsync("/admin/api/v1/sign-in", new { userName = "nobody", password = "wrong" });

        wrongPassword.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        unknownName.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Title(wrongPassword)).ShouldBe(await Title(unknownName));

        static async Task<string?> Title(HttpResponseMessage response) =>
            (await response.Content.ReadFromJsonAsync<Problem>())!.Detail;
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_out_the_right_one_too()
    {
        await using var app = await fixture.StartAppAsync();
        await app.CreateFirstAdminAsync();
        var browser = app.CreateBrowser();

        for (var i = 0; i < 5; i++)
        {
            await SignInAsync(browser, IdentityApp.AdminName, "wrong");
        }

        (await SignInAsync(browser, IdentityApp.AdminName, app.AdminPassword)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Guessing_is_slowed_down()
    {
        await using var app = await fixture.StartAppAsync();
        var browser = app.CreateBrowser();

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
        {
            answers.Add(await SignInAsync(browser, $"guess{i}", "wrong"));
        }

        answers.Count(answer => answer == HttpStatusCode.Unauthorized).ShouldBe(10);
        answers[^1].ShouldBe(HttpStatusCode.TooManyRequests);

        using var unknown = await browser.GetAsync("/admin/api/v1/nothing", TestContext.Current.CancellationToken);
        unknown.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/problem+json");
    }

    private sealed record Problem(string? Detail);
}
