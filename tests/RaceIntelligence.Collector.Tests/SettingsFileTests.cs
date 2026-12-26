using Microsoft.Extensions.Configuration;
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
    private const string Name = SettingsFile.Name;

    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>What a collector reads, without what is on this computer.</summary>
    private HostApplicationBuilder Start()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.SetBasePath(_folder).AddJsonFile(Name, optional: true);
        return builder;
    }

    [Fact]
    public void A_host_reads_it_by_itself()
    {
        Write(Name, """{ "Something": "from the file" }""");

        Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _folder })
            .Configuration["Something"].ShouldBe("from the file");
    }

    [Fact]
    public void A_mistake_in_it_is_explained_with_its_line()
    {
        var path = Write(Name, "{\n  \"Collector\": {\n    \"Live\": oops\n  }\n}");

        var explanation = SettingsFile.Explain(Should.Throw<InvalidDataException>(Start), path);

        explanation.ShouldNotBeNull();
        explanation.ShouldContain(path);
        explanation.ShouldContain("line 3");
    }

    [Theory]
    [InlineData("""{ "Collector": { "PollInterval": "1", "PollInterval": "2" } }""", "Collector:PollInterval")]
    [InlineData("[]", "Array")]
    public void So_is_one_that_is_not_about_a_line(string text, string what)
    {
        var path = Write(Name, text);

        var explanation = SettingsFile.Explain(Should.Throw<InvalidDataException>(Start), path);

        explanation.ShouldNotBeNull();
        explanation.ShouldContain(path);
        explanation.ShouldContain(what);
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

    [Theory]
    [InlineData("Live", "ClientId", "\"not an id\"")]
    [InlineData("Ingest", "BufferCapacity", "2147483648")]
    public async Task A_value_of_the_wrong_kind_is_named(string plugin, string setting, string value)
    {
        Write(Name, $$"""{ "Collector": { "{{plugin}}": { "{{setting}}": {{value}} } } }""");

        SettingsFile.Explain(await StartWithoutAddressAsync(), Name).ShouldNotBeNull().ShouldContain($"Collector:{plugin}:{setting}");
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
        live.ClientName.ShouldBe("Kevin Magnussen");
    }

    [Fact]
    public void What_is_not_about_the_settings_is_not_explained() =>
        SettingsFile.Explain(new InvalidOperationException("Something broke.", new FormatException()), Name).ShouldBeNull();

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
