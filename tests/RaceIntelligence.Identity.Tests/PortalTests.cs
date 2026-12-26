using System.Net;
using System.Text;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests;

[Collection(IdentityPostgresCollection.Name)]
public sealed class PortalTests(IdentityPostgresFixture fixture) : IDisposable
{
    private readonly DirectoryInfo _files = Directory.CreateTempSubdirectory("portal");

    [Fact]
    public async Task The_page_opens_without_a_login_and_may_only_load_its_own_files()
    {
        await File.WriteAllTextAsync(Path.Combine(_files.FullName, "index.html"), "the portal", TestContext.Current.CancellationToken);
        var assets = _files.CreateSubdirectory("assets");
        await File.WriteAllTextAsync(Path.Combine(assets.FullName, "app-1a2b.js"), "", TestContext.Current.CancellationToken);
        await using var app = await fixture.StartAppAsync(_files.FullName);
        var browser = app.CreateClient();

        using var page = await browser.GetAsync("/admin/", TestContext.Current.CancellationToken);
        (await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("the portal");
        page.Headers.GetValues("Content-Security-Policy").Single().ShouldBe(
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; " +
            "form-action 'self'; base-uri 'none'; frame-ancestors 'none'; require-trusted-types-for 'script'; trusted-types 'none'");
        page.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
        page.Headers.GetValues("Permissions-Policy").Single().ShouldContain("camera=()");
        page.Headers.GetValues("Cross-Origin-Opener-Policy").Single().ShouldBe("same-origin");
        page.Headers.GetValues("Cross-Origin-Resource-Policy").Single().ShouldBe("same-origin");
        page.Headers.CacheControl!.NoCache.ShouldBeTrue();

        using var script = await browser.GetAsync("/admin/assets/app-1a2b.js", TestContext.Current.CancellationToken);
        script.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromDays(365));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/admin")]
    public async Task Who_leaves_out_the_end_of_the_address_gets_to_the_page(string address)
    {
        await using var app = await fixture.StartAppAsync(_files.FullName);
        using var response = await app.CreateClient(new() { AllowAutoRedirect = false })
            .GetAsync(address, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        // Without a name or a scheme, because a proxy may have changed both.
        response.Headers.Location!.OriginalString.ShouldBe("/admin/");
    }

    [Fact]
    public async Task An_answer_is_never_cached_and_an_unknown_address_is_not_the_page()
    {
        using var account = await fixture.App().CreateBrowser().GetAsync("/admin/api/v1/account", TestContext.Current.CancellationToken);
        account.Headers.CacheControl!.NoStore.ShouldBeTrue();

        using var body = new StringContent("{", Encoding.UTF8, "application/json");
        using var mistake = await fixture.App().CreateBrowser().PostAsync("/admin/api/v1/sign-in", body, TestContext.Current.CancellationToken);
        mistake.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        mistake.Headers.Contains("Content-Security-Policy").ShouldBeTrue();
        mistake.Headers.CacheControl!.NoStore.ShouldBeTrue();

        using var unknown = await fixture.App().CreateBrowser().GetAsync("/admin/api/v1/nothing", TestContext.Current.CancellationToken);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    public void Dispose() => _files.Delete(recursive: true);
}
