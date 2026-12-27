using System.Diagnostics;
using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;
using StackExchange.Redis;

namespace RaceIntelligence.Web.Tests.Integration;

/// <summary>Two whole hubs on real ports, with a real Redis between them.</summary>
public sealed class SeveralHubsOverRedisTests(RedisFixture fixture) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static readonly Guid Client = Guid.NewGuid();

    private IConnectionMultiplexer _redis = null!;
    private LiveHubServer _keeper = null!;
    private LiveHubServer _other = null!;

    public async ValueTask InitializeAsync()
    {
        _redis = await fixture.StartEmptyAsync();
        var settings = fixture.HubSettings;
        settings["Live:RoomSweepInterval"] = "00:00:01";
        _keeper = await LiveHubServer.StartAsync(settings);
        _other = await LiveHubServer.StartAsync(settings);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var one in (IAsyncDisposable?[])[_other, _keeper, _redis])
        {
            if (one is not null)
            {
                await one.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task A_race_goes_on_when_the_keeper_is_stopped()
    {
        using var collector = await PublishAsync(_keeper);
        await DriveAsync(collector, laps: 1);
        await DriveAsync(collector, laps: 2);
        using var viewer = await _other.ConnectViewerAsync();
        var roomId = await WatchAsync(viewer);
        await LiveHubServer.SendAsync(viewer, new SubscribeLapHistoryCommand("1"));
        await LiveHubServer.ReceiveUntilAsync<LapHistoryMessage>(viewer, laps => laps.Laps.Count == 1);

        var stopping = Stopwatch.StartNew();
        await _keeper.StopAsync();
        stopping.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5), "connections that are open must not hold it up.");

        using var again = await PublishAsync(_other);
        await DriveAsync(again, laps: 3);
        var laps = await LiveHubServer.ReceiveUntilAsync<LapHistoryMessage>(viewer, laps => laps.Laps.Count > 1);

        laps.RoomId.ShouldBe(roomId);
        laps.Laps.Select(lap => lap.LapNumber).ShouldBe([2, 3]);
    }

    /// <summary>Longer than the claim lasts, so that nobody is the keeper when Redis answers again.</summary>
    [Fact]
    public async Task A_race_goes_on_when_redis_was_away()
    {
        using var collector = await PublishAsync(_other);
        await DriveAsync(collector, laps: 1);
        using var viewer = await _other.ConnectViewerAsync();
        var roomId = await WatchAsync(viewer);
        await ShouldBecomeAsync(HealthStatus.Healthy);

        await fixture.FreezeAsync();
        try
        {
            await ShouldBecomeAsync(HealthStatus.Unhealthy);
            await Task.Delay(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
        }
        finally
        {
            await fixture.WakeAsync();
        }

        await ShouldBecomeAsync(HealthStatus.Healthy);
        await DriveAsync(collector, laps: 7);
        (await LiveHubServer.ReceiveUntilAsync<TowerSnapshotMessage>(viewer, tower => tower.Drivers[0].CompletedLaps == 7))
            .RoomId.ShouldBe(roomId);
    }

    private static async Task<ClientWebSocket> PublishAsync(LiveHubServer hub)
    {
        var collector = await hub.ConnectPublisherAsync();
        await LiveHubServer.SendAsync(collector, LiveDtoFactory.Hello(Client));
        await LiveHubServer.SendAsync(collector, LiveDtoFactory.SessionFrame(simDriverId: "1"));
        return collector;
    }

    private static Task DriveAsync(ClientWebSocket collector, int laps)
    {
        var driver = LiveDtoFactory.Driver("1", position: 1, completedLaps: laps, previousLapTime: TimeSpan.FromSeconds(80 + laps));
        var timing = LiveDtoFactory.StandingsFrameOf(LiveDtoFactory.RecordingId, driver);
        return LiveHubServer.SendAsync(collector, timing with { CapturedAtUtc = DateTimeOffset.UtcNow });
    }

    private static async Task<string> WatchAsync(ClientWebSocket viewer)
    {
        var list = await LiveHubServer.ReceiveUntilAsync<RoomListMessage>(viewer, list => list.Rooms.Count == 1);
        await LiveHubServer.SendAsync(viewer, new WatchRoomCommand(list.Rooms[0].RoomId));
        return (await LiveHubServer.ReceiveUntilAsync<TowerSnapshotMessage>(viewer)).RoomId;
    }

    private async Task ShouldBecomeAsync(HealthStatus status)
    {
        var health = _other.Services.GetRequiredService<HealthCheckService>();
        for (var i = 0; i < 100; i++)
        {
            if ((await health.CheckHealthAsync(TestContext.Current.CancellationToken)).Status == status)
            {
                return;
            }

            await Task.Delay(200, TestContext.Current.CancellationToken);
        }

        throw new ShouldAssertException($"The hub never became {status}.");
    }
}
