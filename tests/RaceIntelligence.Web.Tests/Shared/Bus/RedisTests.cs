using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;
using StackExchange.Redis;

namespace RaceIntelligence.Web.Tests.Shared.Bus;

/// <summary>The claim and the bus against a real Redis, because the rules are in scripts that run there.</summary>
public sealed class RedisTests(RedisFixture fixture) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static readonly SavedRaces Nothing = new([], new Dictionary<string, string>(), new Dictionary<Guid, long>());

    private IConnectionMultiplexer _redis = null!;
    private RedisKeeperClaim _claim = null!;

    public async ValueTask InitializeAsync()
    {
        _redis = await fixture.StartEmptyAsync();
        _claim = new RedisKeeperClaim(_redis);
    }

    public ValueTask DisposeAsync() => _redis is null ? ValueTask.CompletedTask : _redis.DisposeAsync();

    [Fact]
    public async Task Only_one_hub_is_the_keeper()
    {
        var turns = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _claim.TryTakeAsync()));

        var keeper = turns.OfType<KeeperTurn>().ShouldHaveSingleItem().Keeper;
        (await _claim.RenewAsync(keeper)).ShouldBeTrue();
        (await _claim.RenewAsync(keeper - 1)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_keeper_that_does_not_renew_its_claim_is_replaced_by_one_with_a_higher_number()
    {
        var first = (await _claim.TryTakeAsync()).ShouldNotBeNull();
        var left = await _redis.GetDatabase().KeyTimeToLiveAsync(LiveRedis.KeeperKey);
        left.ShouldNotBeNull().ShouldBeInRange(TimeSpan.FromSeconds(3), KeeperService.ClaimLasts);

        // What Redis does when the time is up.
        await _redis.GetDatabase().KeyDeleteAsync(LiveRedis.KeeperKey);
        var second = (await _claim.TryTakeAsync()).ShouldNotBeNull();

        second.Keeper.ShouldBeGreaterThan(first.Keeper);
        (await _claim.RenewAsync(first.Keeper)).ShouldBeFalse();
    }

    [Fact]
    public async Task Who_gives_up_hands_over_the_races_at_once()
    {
        var first = (await _claim.TryTakeAsync()).ShouldNotBeNull();
        first.SavedRaces.ShouldBeNull();
        var races = Nothing with { MovedTo = new Dictionary<string, string> { ["here"] = "there" } };

        await _claim.GiveUpAsync(first.Keeper, races);
        var second = (await _claim.TryTakeAsync()).ShouldNotBeNull();
        SavedRaces.FromBytes(second.SavedRaces).MovedTo.ShouldBe(races.MovedTo);

        // It was slow, and there is another one by now.
        await _claim.GiveUpAsync(first.Keeper, Nothing);
        (await _claim.RenewAsync(second.Keeper)).ShouldBeTrue();
        SavedRaces.FromBytes(await SavedAsync()).MovedTo.ShouldBe(races.MovedTo);
    }

    [Fact]
    public async Task What_the_keeper_sends_arrives_in_its_order_and_after_what_it_has_saved()
    {
        await using var bus = new RedisLiveBus(_redis, NullLogger<RedisLiveBus>.Instance);
        var received = new ConcurrentQueue<int>();
        var savedWhenLastArrived = new TaskCompletionSource<byte[]?>();
        bus.ListenAsHub(message =>
        {
            received.Enqueue(BitConverter.ToInt32(message.Span));
            if (received.Count == 1000)
            {
                savedWhenLastArrived.SetResult(_redis.GetDatabase().StringGet(LiveRedis.RacesKey));
            }
        });
        await ListenedToAsync(LiveRedis.ToHubs);

        var keeper = (await _claim.TryTakeAsync()).ShouldNotBeNull().Keeper;
        for (var i = 0; i < 1000; i++)
        {
            var races = i % 100 == 0 ? Nothing with { MovedTo = new Dictionary<string, string> { ["at"] = $"{i}" } } : null;
            bus.SendToHubs(keeper, BitConverter.GetBytes(i), races);
        }

        var saved = await savedWhenLastArrived.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        received.ShouldBe(Enumerable.Range(0, 1000));
        SavedRaces.FromBytes(saved).MovedTo["at"].ShouldBe("900");
    }

    /// <summary>Otherwise it would fall further and further behind, and need more and more memory.</summary>
    [Fact]
    public async Task Who_can_not_keep_up_skips_what_has_piled_up()
    {
        await using var bus = new RedisLiveBus(_redis, NullLogger<RedisLiveBus>.Instance);
        var received = new BlockingCollection<int>();
        using var goesOn = new ManualResetEventSlim();
        bus.ListenAsHub(message =>
        {
            received.Add(BitConverter.ToInt32(message.Span));
            goesOn.Wait(TimeSpan.FromSeconds(30));
        });
        await ListenedToAsync(LiveRedis.ToHubs);
        await _redis.GetSubscriber().PublishAsync(LiveRedis.ToHubs, BitConverter.GetBytes(0));
        received.TryTake(out var first, TimeSpan.FromSeconds(10)).ShouldBeTrue();
        first.ShouldBe(0);

        // It comes over the same connection, so whatever it has got is waiting for the other one as well.
        var keepsUp = await _redis.GetSubscriber().SubscribeAsync(LiveRedis.ToHubs);
        for (var i = 1; i < 6000; i++)
        {
            await _redis.GetSubscriber().PublishAsync(LiveRedis.ToHubs, BitConverter.GetBytes(i), CommandFlags.FireAndForget);
        }

        while (BitConverter.ToInt32((byte[])(await keepsUp.ReadAsync(TestContext.Current.CancellationToken)).Message!) != 5999)
        {
        }

        goesOn.Set();
        received.TryTake(out var second, TimeSpan.FromSeconds(10)).ShouldBeTrue();
        second.ShouldBe(5999);
    }

    [Fact]
    public async Task Who_is_no_longer_the_keeper_changes_nothing()
    {
        await using var bus = new RedisLiveBus(_redis, NullLogger<RedisLiveBus>.Instance);
        var received = new BlockingCollection<int>();
        bus.ListenAsHub(message => received.Add(BitConverter.ToInt32(message.Span)));
        await ListenedToAsync(LiveRedis.ToHubs);
        var first = (await _claim.TryTakeAsync()).ShouldNotBeNull().Keeper;
        await _claim.GiveUpAsync(first, Nothing);
        var second = (await _claim.TryTakeAsync()).ShouldNotBeNull().Keeper;

        bus.Save(first, Nothing with { MovedTo = new Dictionary<string, string> { ["here"] = "there" } });
        bus.SendToHubs(first, BitConverter.GetBytes(1));
        bus.SendToHubs(second, BitConverter.GetBytes(2));

        received.TryTake(out var only, TimeSpan.FromSeconds(10)).ShouldBeTrue();
        only.ShouldBe(2);
        SavedRaces.FromBytes(await SavedAsync()).MovedTo.ShouldBeEmpty();
    }

    [Fact]
    public async Task What_hubs_send_arrives_while_the_keeper_listens()
    {
        await using var bus = new RedisLiveBus(_redis, NullLogger<RedisLiveBus>.Instance);
        var received = new BlockingCollection<int>();
        using (bus.ListenAsKeeper(message => received.Add(BitConverter.ToInt32(message.Span))))
        {
            await ListenedToAsync(LiveRedis.ToKeeper);
            for (var i = 0; i < 500; i++)
            {
                bus.SendToKeeper(BitConverter.GetBytes(i));
            }

            var all = new List<int>();
            while (all.Count < 500 && received.TryTake(out var next, TimeSpan.FromSeconds(10)))
            {
                all.Add(next);
            }

            all.ShouldBe(Enumerable.Range(0, 500));
        }

        await ListenedToAsync(LiveRedis.ToKeeper, by: 0);
    }

    private async Task<byte[]?> SavedAsync() => await _redis.GetDatabase().StringGetAsync(LiveRedis.RacesKey);

    private async Task ListenedToAsync(RedisChannel channel, int by = 1)
    {
        for (var i = 0; i < 100; i++)
        {
            var answer = (RedisResult[]?)await _redis.GetDatabase().ExecuteAsync("PUBSUB", "NUMSUB", channel);
            if ((int)answer![1] == by)
            {
                return;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        throw new ShouldAssertException($"Not {by} listen to {channel}.");
    }
}
