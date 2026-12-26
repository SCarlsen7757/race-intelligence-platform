using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Plugins;
using Shouldly;

namespace RaceIntelligence.Collector.Tests;

public class PluginRegistryTests
{
    private sealed class StubPlugin(string id) : ITelemetryPlugin
    {
        public string Id => id;

        public bool WasRegistered { get; private set; }

        public void Register(IHostApplicationBuilder builder) => WasRegistered = true;
    }

    [Theory]
    [InlineData(PluginUse.Always, null, true)]
    [InlineData(PluginUse.Always, "false", true)]
    [InlineData(PluginUse.UnlessTurnedOff, null, true)]
    [InlineData(PluginUse.UnlessTurnedOff, "true", true)]
    [InlineData(PluginUse.UnlessTurnedOff, "false", false)]
    [InlineData(PluginUse.WhenTurnedOn, null, false)]
    [InlineData(PluginUse.WhenTurnedOn, "true", true)]
    [InlineData(PluginUse.WhenTurnedOn, "false", false)]
    public void A_plugin_runs_by_its_use_and_its_setting(PluginUse use, string? enabled, bool runs)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection([new("Collector:Stub:Enabled", enabled)]);
        StubPlugin? made = null;

        var plugins = PluginRegistry.Register(builder, [new PluginCandidate("Stub", use, () => made = new StubPlugin("Stub"))]);

        plugins.ShouldBe(runs ? [made!] : []);
        // One that does not run is not even made, because it may need what nobody has set.
        (made?.WasRegistered ?? false).ShouldBe(runs);
        (made is null).ShouldBe(!runs);
    }
}
