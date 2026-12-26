using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins;
using RaceIntelligence.Core.Telemetry;
using Serilog;
using Serilog.Core;

namespace RaceIntelligence.Collector;

/// <summary>Runs a collector for one simulator. The simulator's own project supplies the plugins and the source.</summary>
public static class CollectorHost
{
    /// <param name="args">Command-line arguments. See <see cref="CollectorCommandLine"/>.</param>
    /// <param name="logFile">
    /// Where the log is kept, besides the console. The date is added to its name. Null for a program that somebody
    /// watches.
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
        string? logFile,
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
            (host, used) = Build(args, logFile, plugins, createSource);
            // The host does it too, but logs a stack trace that hides what is wrong.
            await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync();
        }
        catch (Exception problem) when (SettingsFile.Explain(problem, Path.GetFullPath(SettingsFile.Name)) is { } explanation)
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
        string? logFile,
        IReadOnlyList<PluginCandidate> plugins,
        Func<CollectorOptions, TimeSpan, ILoggerFactory, ITelemetrySource<TSample>> createSource)
        where TSample : class, ITelemetrySample
    {
        var builder = Host.CreateApplicationBuilder(CollectorCommandLine.Expand(args));
        if (logFile is not null)
        {
            // The service defaults log to every sink that is registered.
            builder.Services.AddSingleton<ILogEventSink>(_ => LogTo(logFile));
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

    /// <summary>A driver starts the collector before a race and doesn't watch it, and the window is gone afterwards.</summary>
    private static Logger LogTo(string path) => new LoggerConfiguration()
        // What is logged at all is decided before it comes here.
        .MinimumLevel.Verbose()
        .WriteTo.File(
            path,
            formatProvider: CultureInfo.InvariantCulture,
            outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}",
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 14,
            // A second collector, started by accident, can log too.
            shared: true)
        .CreateLogger();
}
