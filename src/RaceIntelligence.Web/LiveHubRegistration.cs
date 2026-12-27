using System.Threading.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Web.Features.ListRooms;
using RaceIntelligence.Web.Features.PublishTelemetry;
using RaceIntelligence.Web.Features.WatchSession;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Shared.Viewers;

namespace RaceIntelligence.Web;

/// <summary>
/// Registers the live hub's services.
/// </summary>
/// <remarks>
/// Extracted from <c>Program.cs</c> so the end-to-end tests build the hub from the same code the
/// application does. A test that re-declared these registrations could pass against a graph the
/// real host never assembles, which would make it evidence of nothing.
/// </remarks>
public static class LiveHubRegistration
{
    public static void MapLiveFeatures(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPublishTelemetry();
        app.MapWatchSession();
        app.MapListRooms();
    }

    /// <summary>Adds the live hub's options, singletons and background sweeper.</summary>
    public static IServiceCollection AddLiveHub(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Validated at startup, so a missing setting stops the hub instead of failing a request later.
        services.AddOptions<LiveHubOptions>()
            .Bind(configuration.GetSection(LiveHubOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // TryAdd so a test can substitute a controllable clock before calling this.
        services.TryAddSingleton(TimeProvider.System);

        services.AddCollectorKeys(configuration);

        // The hub is a singleton graph holding all live state in memory. Nothing is persisted: a
        // live frame is superseded within milliseconds, the archive path already stores what is
        // worth keeping, and a restart mid-race costs a reconnect rather than data.
        services.AddSingleton<ILiveBus, LocalLiveBus>();

        // The keeper: which sessions there are, and who is in which.
        services.AddSingleton(provider => new KeeperLink(
            provider.GetRequiredService<ILiveBus>(), provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcTicks));
        services.AddSingleton<LiveRoomRegistry>();
        services.AddSingleton<LiveKeeper>();
        services.AddHostedService<LiveRoomJanitor>();

        // The connections. The janitor comes first, because it brings the keeper that the first report goes to.
        services.AddSingleton<HubLink>();
        services.AddSingleton<ConnectionNumbers>();
        services.AddSingleton<LiveCollectors>();
        services.AddSingleton<LiveViewerRegistry>();
        services.AddSingleton<LiveRoomCopies>();
        services.AddHostedService<HubReports>();

        // Neither session type holds per-connection state — that lives in LiveViewer and LiveCollectors —
        // so one instance serves every connection.
        services.AddSingleton<PublisherSession>();
        services.AddSingleton<ViewerSession>();

        // A new connection with an unknown key costs a question to the identity service. A collector
        // that lost its connection waits longer between tries than this allows.
        services.AddRateLimiter(limits =>
        {
            limits.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limits.AddPolicy(PublishRateLimit, context => RateLimitPartition.GetTokenBucketLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
                _ => new TokenBucketRateLimiterOptions
                {
                    TokenLimit = 60,
                    TokensPerPeriod = 10,
                    ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                }));
        });

        return services;
    }

    /// <summary>The limit on new publishing connections.</summary>
    internal const string PublishRateLimit = "publish";

    /// <summary>
    /// Adds what the live endpoints need in front of them: the refusal of other sites, the rate limit and WebSockets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The keep-alive matters more than it looks. Both sockets can be legitimately silent — a
    /// collector between sessions, a viewer watching a room nobody is publishing to — and the tunnel
    /// and any proxy in front of it will drop a connection that has carried nothing for long enough.
    /// Pings keep it open without the application inventing a heartbeat message of its own.
    /// </para>
    /// <para>
    /// A browser lets every page open a socket to every site, and the viewing socket has no key. So the
    /// hub has to refuse the pages of others itself.
    /// </para>
    /// </remarks>
    public static void UseLiveHub(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseOwnPagesOnly();
        app.UseRateLimiter();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
    }
}
