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

        // All live state is in memory. With Redis there can be several hubs, and the races outlive each of them. Nothing
        // is in a database: a live frame is superseded within milliseconds, and the archive path stores what is worth
        // keeping.
        if (configuration.GetConnectionString(LiveRedis.ConnectionName) is { Length: > 0 } address)
        {
            services.AddSingleton(_ => LiveRedis.Connect(address));
            services.AddSingleton<ILiveBus, RedisLiveBus>();
            services.AddSingleton<IKeeperClaim, RedisKeeperClaim>();
        }
        else
        {
            services.AddSingleton<ILiveBus, LocalLiveBus>();
            services.AddSingleton<IKeeperClaim, OnlyHubClaim>();
        }

        // The keeper: which sessions there are, and who is in which. One hub at a time has it.
        services.AddHostedService<KeeperService>();

        // The connections. They come after the keeper, which is there for the first report then.
        services.AddSingleton<HubLink>();
        services.AddSingleton<ConnectionNumbers>();
        services.AddSingleton<LiveCollectors>();
        services.AddSingleton<LiveViewerRegistry>();
        services.AddSingleton<LiveRoomCopies>();
        services.AddHostedService<HubReports>();
        services.AddHealthChecks().AddCheck<LiveHubHealth>("live");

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

        // A hub that is told to stop ends its connections at once, so that they go to another one. By itself it would wait
        // for them to end.
        app.Use(async (context, next) =>
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, app.Lifetime.ApplicationStopping);
            context.RequestAborted = ending.Token;
            await next(context);
        });
    }
}
