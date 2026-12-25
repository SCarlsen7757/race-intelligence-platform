using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins;
using RaceIntelligence.Core.Telemetry;
using Serilog;

namespace RaceIntelligence.Collector;

/// <summary>Runs a collector for one simulator. The simulator's own project supplies the plugins and the source.</summary>
public static class CollectorHost
{
    /// <param name="args">Command-line arguments. Bare flags such as <c>--live</c> are supported.</param>
    /// <param name="plugins">Every plugin this collector can run. Configuration decides which do.</param>
    /// <param name="createSource">
    /// Creates the simulator's source from the collector options, the standings interval and the log. The
    /// interval is <see cref="Timeout.InfiniteTimeSpan"/> when no plugin consumes standings, so the
    /// source can skip its most expensive read.
    /// </param>
    public static void Run<TSample>(
        string[] args,
        IReadOnlyList<PluginCandidate> plugins,
        Func<CollectorOptions, TimeSpan, ILoggerFactory, ITelemetrySource<TSample>> createSource)
        where TSample : class, ITelemetrySample
    {
        var builder = Host.CreateApplicationBuilder(CollectorCommandLine.Expand(args));

        builder.Services.AddSerilog((services, configuration) => configuration
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .WriteTo.Console());

        builder.AddServiceDefaults();

        builder.Services
            .AddOptions<CollectorOptions>()
            .Bind(builder.Configuration.GetSection(CollectorOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSingleton(TimeProvider.System);

        // Before the collect loop, because hosted services stop in reverse order: the loop has to
        // stop first and leave the plugins running to drain what is pending.
        var enabled = PluginRegistry.RegisterEnabled(builder, plugins);

        builder.Services.AddSingleton(sp => createSource(
            sp.GetRequiredService<IOptions<CollectorOptions>>().Value,
            sp.GetServices<IStandingsObserver>()
                .Select(observer => observer.StandingsInterval)
                .DefaultIfEmpty(Timeout.InfiniteTimeSpan)
                .Min(),
            sp.GetRequiredService<ILoggerFactory>()));

        builder.Services.AddHostedService<TelemetryCollectorService<TSample>>();

        var host = builder.Build();

        host.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(CollectorHost))
            .LogInformation("Collector starting with plugins: {Plugins}.", string.Join(", ", enabled.Select(p => p.Id)));

        host.Run();
    }
}
