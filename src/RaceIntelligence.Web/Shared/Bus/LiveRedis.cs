using StackExchange.Redis;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>The connection to Redis, and what the hubs call things there.</summary>
public static class LiveRedis
{
    /// <summary>The name of the connection string. Without it a hub is alone.</summary>
    public const string ConnectionName = "redis";

    // The same part in braces keeps them together in a Redis that is spread over several servers, as the scripts need.
    internal const string KeeperKey = "{raceintel:live}:keeper";
    internal const string LastKeeperKey = "{raceintel:live}:last-keeper";
    internal const string RacesKey = "{raceintel:live}:races";

    internal static readonly RedisChannel ToKeeper = RedisChannel.Literal("{raceintel:live}:to-keeper");
    internal static readonly RedisChannel ToHubs = RedisChannel.Literal("{raceintel:live}:to-hubs");

    /// <summary>How long the races are kept without a keeper. After that nobody comes back to them.</summary>
    internal static readonly TimeSpan RacesLast = TimeSpan.FromHours(1);

    /// <summary>
    /// Connects, now or as soon as Redis is there. Nothing waits for it to come back, because old timing is worthless.
    /// </summary>
    public static IConnectionMultiplexer Connect(string address)
    {
        var options = ConfigurationOptions.Parse(address);
        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;
        options.ConnectTimeout = options.AsyncTimeout = options.SyncTimeout = 2000;
        options.KeepAlive = 2;
        options.ReconnectRetryPolicy = new LinearRetry(1000);
        return ConnectionMultiplexer.Connect(options);
    }
}
