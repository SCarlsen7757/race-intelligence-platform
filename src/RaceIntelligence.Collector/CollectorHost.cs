using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins;
using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Collector;

/// <summary>Runs a collector for one simulator. The simulator's own project supplies the plugins and the source.</summary>
public static class CollectorHost
{
    /// <param name="args">Command-line arguments. See <see cref="CollectorCommandLine"/>.</param>
    /// <param name="settingsFile">
    /// The name of the file from the admin portal, which is read from beside the program. Null for a program that must
    /// not find a server that way.
    /// </param>
    /// <param name="plugins">Every plugin this collector can run.</param>
    /// <param name="createSource">
    /// Creates the simulator's source from the collector options, the standings interval and the log. The
    /// interval is <see cref="Timeout.InfiniteTimeSpan"/> when no plugin consumes standings, so the
    /// source can skip its most expensive read.
    /// </param>
    /// <returns>The exit code of the program: 1 when it could not start with its settings.</returns>
    public static async Task<int> RunAsync<TSample>(
        string[] args,
        string? settingsFile,
        IReadOnlyList<PluginCandidate> plugins,
        Func<CollectorOptions, TimeSpan, ILoggerFactory, ITelemetrySource<TSample>> createSource)
        where TSample : class, ITelemetrySample
    {
        // The settings and the logs are beside the program, wherever it is started from.
        Environment.CurrentDirectory = AppContext.BaseDirectory;

        IHost host;
        IReadOnlyList<ITelemetryPlugin> used;
        try
        {
            (host, used) = Build(args, settingsFile, plugins, createSource);
            // The host does it too, but logs a stack trace that hides what is wrong.
            await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync();
        }
        catch (Exception problem) when (SettingsFile.Explain(problem, settingsFile is null ? null : Path.GetFullPath(settingsFile)) is { } explanation)
        {
            Console.Error.WriteLine(explanation);
            // Started with a double click, the window would be gone before anybody has read it.
            if (!Console.IsInputRedirected)
            {
                Console.Error.WriteLine($"{Environment.NewLine}Press a key to close this window.");
                Console.ReadKey(intercept: true);
            }

            return 1;
        }

        host.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(CollectorHost))
            .LogInformation("Collector starting with plugins: {Plugins}.", string.Join(", ", used.Select(plugin => plugin.Id)));

        await host.RunAsync();
        return 0;
    }

    private static (IHost Host, IReadOnlyList<ITelemetryPlugin> Plugins) Build<TSample>(
        string[] args,
        string? settingsFile,
        IReadOnlyList<PluginCandidate> plugins,
        Func<CollectorOptions, TimeSpan, ILoggerFactory, ITelemetrySource<TSample>> createSource)
        where TSample : class, ITelemetrySample
    {
        var builder = Host.CreateApplicationBuilder(CollectorCommandLine.Expand(args));
        if (settingsFile is not null)
        {
            SettingsFile.Add(builder.Configuration, settingsFile);
        }

        builder.AddServiceDefaults();

        builder.Services
            .AddOptions<CollectorOptions>()
            .Bind(builder.Configuration.GetSection(CollectorOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSingleton(TimeProvider.System);

        // Before the collect loop, because hosted services stop in reverse order: the loop has to
        // stop first and leave the plugins running to drain what is pending.
        var used = PluginRegistry.Register(builder, plugins);

        builder.Services.AddSingleton(sp => createSource(
            sp.GetRequiredService<IOptions<CollectorOptions>>().Value,
            sp.GetServices<IStandingsObserver>()
                .Select(observer => observer.StandingsInterval)
                .DefaultIfEmpty(Timeout.InfiniteTimeSpan)
                .Min(),
            sp.GetRequiredService<ILoggerFactory>()));

        builder.Services.AddHostedService<TelemetryCollectorService<TSample>>();

        return (builder.Build(), used);
    }
}
