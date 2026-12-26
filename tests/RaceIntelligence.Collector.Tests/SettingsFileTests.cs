using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Live.Contracts.Publish;
using Shouldly;

namespace RaceIntelligence.Collector.Tests;

public sealed class SettingsFileTests : IDisposable
{
    private const string Name = "appsettings.a-game.json";
    private const string Address = "Collector:Live:BaseUrl";

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Json(string address) => $$"""{ "Collector": { "Live": { "BaseUrl": "{{address}}" } } }""";

    private HostApplicationBuilder Start(params string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = _folder });
        SettingsFile.Add(builder.Configuration, Name);
        return builder;
    }

    [Fact]
    public void It_is_stronger_than_the_programs_own_settings_and_weaker_than_the_command_line()
    {
        Write("appsettings.json", Json("the program"));
        Start().Configuration[Address].ShouldBe("the program");

        Write(Name, Json("the file"));
        Start().Configuration[Address].ShouldBe("the file");
        Start($"--{Address}", "the command line").Configuration[Address].ShouldBe("the command line");
    }

    [Fact]
    public void It_is_weaker_than_an_environment_variable()
    {
        Write(Name, Json("the file"));

        // Its place says so, and a test can't set a variable without setting it for the others too.
        var sources = Start().Configuration.Sources.Select(source => source.GetType().Name).ToList();
        sources.LastIndexOf("JsonConfigurationSource").ShouldBeLessThan(sources.LastIndexOf("EnvironmentVariablesConfigurationSource"));
    }

    [Fact]
    public void A_mistake_in_it_is_explained_with_its_line()
    {
        var path = Write(Name, "{\n  \"Collector\": {\n    \"Live\": oops\n  }\n}");

        var explanation = SettingsFile.Explain(Should.Throw<InvalidDataException>(() => Start()), path);

        explanation.ShouldNotBeNull();
        explanation.ShouldContain(path);
        explanation.ShouldContain("line 3");
    }

    [Fact]
    public async Task Without_it_the_driver_is_told_where_it_belongs_and_what_is_missing()
    {
        var path = Path.Combine(_folder, Name);

        var explanation = SettingsFile.Explain(await StartWithoutAddressAsync(), path);

        explanation.ShouldNotBeNull();
        explanation.ShouldStartWith($"There is no {Name} in {_folder}. ");
        foreach (var setting in (string[])["Ingest:BaseUrl", "Ingest:ApiKey", "Live:BaseUrl", "Live:ApiKey"])
        {
            explanation.ShouldContain($"- 'Collector:{setting}'");
        }

        Write(Name, "{}");
        SettingsFile.Explain(await StartWithoutAddressAsync(), path).ShouldNotBeNull().ShouldStartWith("Something is missing or wrong in the settings:");
    }

    [Fact]
    public async Task A_value_of_the_wrong_kind_is_named()
    {
        Write(Name, """{ "Collector": { "Live": { "ClientId": "not an id" } } }""");

        SettingsFile.Explain(await StartWithoutAddressAsync(), Name).ShouldNotBeNull().ShouldContain("Collector:Live:ClientId");
    }

    /// <summary>The tests of the portal hold what it makes to the same file.</summary>
    [Fact]
    public async Task The_file_from_the_admin_portal_is_all_that_a_collector_needs()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "collector-settings.json");
        Write(Name, await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken));

        using var host = WithPlugins();
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);

        var ingest = host.Services.GetRequiredService<IOptions<IngestOptions>>().Value;
        var live = host.Services.GetRequiredService<IOptions<LiveOptions>>().Value;
        ingest.BaseUrl.ShouldBe("https://rip.example.com/a-game/ingest/");
        live.BaseUrl.ShouldBe("https://rip.example.com/");
        ingest.ApiKey.ShouldBe("rik_shown-once");
        live.ApiKey.ShouldBe(ingest.ApiKey);
        live.ClientId.ShouldBe(Guid.Parse("0b6f3c1e-52a7-4f0e-9d53-6d1d8a3f7c42"));
        live.ClientName.ShouldBe("Gaming PC");
    }

    [Fact]
    public void What_is_not_about_the_settings_is_not_explained() =>
        SettingsFile.Explain(new InvalidOperationException("Something broke."), Name).ShouldBeNull();

    private IHost WithPlugins()
    {
        var builder = Start();
        new IngestPlugin<FakeSample>().Register(builder);
        new LivePlugin<FakeSample> { GameKey = "a-game", Projection = new NoProjection() }.Register(builder);
        return builder.Build();
    }

    private async Task<Exception> StartWithoutAddressAsync()
    {
        using var host = WithPlugins();
        return await Should.ThrowAsync<Exception>(() => host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync());
    }

    private sealed class NoProjection : ILiveProjection<FakeSample>
    {
        public void Reset()
        {
        }

        public byte[]? Project(FakeSample sample, LiveRate rate) => null;
    }
}
