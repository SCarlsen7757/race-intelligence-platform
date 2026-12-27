using RaceIntelligence.Containers.TestSupport;
using RaceIntelligence.Web.Shared.Bus;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace RaceIntelligence.Web.Tests.Support;

/// <summary>A real Redis in a container. Without Docker it skips the test that uses it.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private RedisContainer? _container;
    private string? _skipReason;

    /// <summary>The connection string.</summary>
    public string Address
    {
        get
        {
            SkipIfUnavailable();
            return _container!.GetConnectionString();
        }
    }

    /// <summary>The settings of a hub that is one of several.</summary>
    public Dictionary<string, string?> HubSettings => new() { [$"ConnectionStrings:{LiveRedis.ConnectionName}"] = Address };

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        try
        {
            _container = new RedisBuilder("redis:8").Build();
            await _container.StartAsync();
        }
        catch (Exception ex) when (ContainerRuntime.IsMissing())
        {
            _skipReason = $"Docker is not running: {ex.Message}";
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    /// <summary>Connects as a hub does, to a Redis without anything in it.</summary>
    public async Task<IConnectionMultiplexer> StartEmptyAsync()
    {
        var redis = LiveRedis.Connect(Address);
        await redis.GetDatabase().KeyDeleteAsync([LiveRedis.KeeperKey, LiveRedis.LastKeeperKey, LiveRedis.RacesKey]);
        return redis;
    }

    /// <summary>Stops answering, without ending the connections.</summary>
    public Task FreezeAsync() => _container!.PauseAsync(TestContext.Current.CancellationToken);

    /// <summary>Answers again.</summary>
    public Task WakeAsync() => _container!.UnpauseAsync(TestContext.Current.CancellationToken);

    private void SkipIfUnavailable() => Assert.SkipUnless(_skipReason is null, _skipReason ?? "");
}
