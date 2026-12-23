using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests.Features.CreateFirstAdmin;

[Collection(IdentityPostgresCollection.Name)]
public sealed class CreateFirstAdminTests(IdentityPostgresFixture fixture)
{
    private static object Setup(IdentityApp app, string? code, string? password = null) =>
        new { code, userName = IdentityApp.AdminName, password = password ?? app.AdminPassword };

    [Fact]
    public async Task The_code_from_the_log_creates_an_admin_and_signs_them_in()
    {
        fixture.SkipIfUnavailable();
        await using var app = await fixture.StartAppAsync();

        var browser = await app.CreateFirstAdminAsync();

        (await browser.GetFromJsonAsync<AccountPayload>("/api/v1/account"))
            .ShouldBe(new AccountPayload(IdentityApp.AdminName, NeedsSetup: false));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("0000000000000000")]
    public async Task Any_other_code_is_refused(string? code)
    {
        fixture.SkipIfUnavailable();
        await using var app = await fixture.StartAppAsync();

        using var response = await app.CreateBrowser().PostAsJsonAsync("/api/v1/setup", Setup(app, code));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_weak_password_is_refused_and_the_code_still_works()
    {
        fixture.SkipIfUnavailable();
        await using var app = await fixture.StartAppAsync();

        using var response = await app.CreateBrowser().PostAsJsonAsync("/api/v1/setup", Setup(app, app.SetupCode, "short"));
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        await app.CreateFirstAdminAsync();
    }

    [Fact]
    public async Task The_code_works_once_even_for_two_requests_at_the_same_time()
    {
        fixture.SkipIfUnavailable();
        await using var app = await fixture.StartAppAsync();
        var code = app.SetupCode;

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => app.CreateBrowser().PostAsJsonAsync(
            "/api/v1/setup", new { code, userName = $"admin{i}", password = app.AdminPassword })));

        responses.Count(response => response.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(response => response.StatusCode == HttpStatusCode.Conflict).ShouldBe(3);
    }
}
