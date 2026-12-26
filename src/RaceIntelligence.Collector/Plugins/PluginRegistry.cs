using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using RaceIntelligence.Collector.Abstractions;

namespace RaceIntelligence.Collector.Plugins;

/// <summary>Decides which plugins run and lets each register its own services.</summary>
/// <remarks>
/// The plugins a collector <i>can</i> run are fixed when it is built. That keeps the build trimmable, avoids a public
/// plugin API to keep compatible, and makes a wrong setting a failure at the start and not in the middle of a race.
/// </remarks>
public static class PluginRegistry
{
    /// <summary>Registers every plugin that is used, and returns them.</summary>
    public static IReadOnlyList<ITelemetryPlugin> Register(
        IHostApplicationBuilder builder,
        IReadOnlyList<PluginCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(candidates);

        var plugins = candidates
            .Where(candidate => IsUsed(builder.Configuration, candidate))
            .Select(candidate => candidate.Create())
            .ToList();
        plugins.ForEach(plugin => plugin.Register(builder));

        return plugins;
    }

    private static bool IsUsed(IConfiguration configuration, PluginCandidate candidate) =>
        candidate.Use is PluginUse.Always
        || (configuration.GetValue<bool?>($"{CollectorOptions.SectionName}:{candidate.Id}:Enabled")
            ?? candidate.Use is PluginUse.UnlessTurnedOff);
}

/// <summary>Whether a plugin runs. The last two follow <c>Collector:&lt;Id&gt;:Enabled</c> when it is set.</summary>
public enum PluginUse
{
    /// <summary>No setting turns it off.</summary>
    Always,
    UnlessTurnedOff,
    WhenTurnedOn,
}

/// <summary>A plugin that the collector can run.</summary>
/// <param name="Id">Matches <see cref="ITelemetryPlugin.Id"/> and the name of its block in the settings.</param>
/// <param name="Use">Whether it runs.</param>
/// <param name="Create">Builds the plugin. Called only when it runs.</param>
public sealed record PluginCandidate(string Id, PluginUse Use, Func<ITelemetryPlugin> Create);
