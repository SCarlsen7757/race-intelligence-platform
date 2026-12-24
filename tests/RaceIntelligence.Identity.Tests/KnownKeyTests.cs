using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RaceIntelligence.Identity.Api.Auth;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Identity.Tests;

[Collection(IdentityPostgresCollection.Name)]
public sealed class KnownKeyTests(IdentityPostgresFixture fixture)
{
    [Fact]
    public async Task A_key_that_was_chosen_beforehand_opens_the_server_and_is_added_once()
    {
        fixture.SkipIfUnavailable();
        var app = fixture.App();
        var key = app.ChosenKey;

        var written = new StringWriter();
        var output = TextWriter.Synchronized(written);
        // At the same time, as when the server is started twice.
        var codes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => KnownKey.RunAsync(app.Services, "Demo", output))));
        codes.ShouldAllBe(code => code == 0);
        var owner = await OwnerOfAsync(key);
        (owner.Name, owner.MayUpload("raceroom")).ShouldBe(("Demo", true));

        (await KnownKey.RunAsync(app.Services, "Demo", output)).ShouldBe(0);
        (await OwnerOfAsync(key)).KeyId.ShouldBe(owner.KeyId);
        written.ToString().ShouldContain("Demo can upload now.");
        written.ToString().ShouldNotContain(key);
    }

    [Fact]
    public async Task Without_a_key_it_says_which_setting_is_missing()
    {
        var output = new StringWriter();
        await using var services = new ServiceCollection().AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).BuildServiceProvider();

        (await KnownKey.RunAsync(services, "Demo", output)).ShouldBe(1);

        output.ToString().ShouldContain("Identity:KnownKey");
    }

    private async Task<CollectorOwner> OwnerOfAsync(string key)
    {
        using var response = await fixture.App().CreateService().PostAsJsonAsync(
            "/service/v1/keys/resolve", new ResolveKeyRequest(CollectorKeyFormat.Digest(key)));
        return (await response.Content.ReadFromJsonAsync<ResolveKeyResponse>())!.Owner.ShouldNotBeNull();
    }
}
