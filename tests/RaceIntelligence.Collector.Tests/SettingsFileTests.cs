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
    private const string Name = "appsettings.a-game.json";
    private const string Address = "Collector:Live:BaseUrl";

    private readonly string _environment = $"TEST_{Guid.NewGuid():N}_";
    private readonly string _folder = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Json(string address) => $$"""{ "Collector": { "Live": { "BaseUrl": "{{address}}" } } }""";

    /// <summary>What a collector reads, apart from the environment: only what this test has put there.</summary>
    private HostApplicationBuilder Start(params string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration
            .SetBasePath(_folder)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables(_environment)
            .AddCommandLine(args);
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
        Environment.SetEnvironmentVariable($"{_environment}{Address.Replace(":", "__", StringComparison.Ordinal)}", "the environment");

        Start().Configuration[Address].ShouldBe("the environment");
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

    [Theory]
    [InlineData("""{ "Collector": { "PollInterval": "1", "PollInterval": "2" } }""", "Collector:PollInterval")]
    [InlineData("[]", "Array")]
    public void So_is_one_that_is_not_about_a_line(string text, string what)
    {
        var path = Write(Name, text);

        var explanation = SettingsFile.Explain(Should.Throw<InvalidDataException>(() => Start()), path);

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

    [Fact]
    public void What_is_not_about_the_settings_is_not_explained() =>
        SettingsFile.Explain(new InvalidOperationException("Something broke.", new FormatException()), Name).ShouldBeNull();

    private async Task<Exception> StartWithoutAddressAsync()
    {
        var builder = Start();
        new IngestPlugin<FakeSample>().Register(builder);
        new LivePlugin<FakeSample> { GameKey = "a-game", Projection = new NoProjection() }.Register(builder);
        using var host = builder.Build();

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
