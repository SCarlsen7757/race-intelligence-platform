using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Web.Shared;
using RaceIntelligence.Web.Shared.Bus;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Shared.Rooms;

/// <summary>When a hub becomes the keeper and when it stops being one, second by second.</summary>
public sealed class KeeperServiceTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-08-16T12:00:00Z", null));
    private readonly TestLiveBus _bus = new() { Keeper = 0 };
    private readonly Lifetime _lifetime = new();
    private readonly Claim _claim = new();
    private readonly KeeperService _service;

    public KeeperServiceTests() => _service = new KeeperService(
        _claim, _bus, Options.Create(new LiveHubOptions()), _lifetime, _time, NullLoggerFactory.Instance);

    public async ValueTask DisposeAsync()
    {
        await _service.StopAsync(TestContext.Current.CancellationToken);
        _service.Dispose();
    }

    [Fact]
    public async Task It_becomes_the_keeper_before_the_hub_takes_connections()
    {
        await StartAsync();

        _bus.SentToHubs.ShouldBe(1);
    }

    [Fact]
    public async Task It_waits_while_another_hub_is_the_keeper()
    {
        _claim.IsTaken = true;
        await StartAsync();
        await SecondsAsync(10);
        _bus.SentToHubs.ShouldBe(0);

        _claim.IsTaken = false;
        await SecondsAsync(1);

        _bus.SentToHubs.ShouldBe(1);
    }

    /// <summary>After as long as the claim lasts, another hub can have it.</summary>
    [Fact]
    public async Task It_stops_being_the_keeper_when_it_can_not_renew_its_claim()
    {
        await StartAsync();
        _claim.Fails = true;
        await SecondsAsync(4);
        var before = _claim.Renewals;
        await SecondsAsync(3);

        _claim.Renewals.ShouldBe(before + 1);
        _claim.Fails = false;
        await SecondsAsync(1);
        _claim.Keeper.ShouldBe(2);
    }

    [Fact]
    public async Task It_stops_at_once_when_another_hub_has_the_claim()
    {
        await StartAsync();
        _claim.IsTaken = true;
        await SecondsAsync(3);

        _claim.Renewals.ShouldBe(1);
    }

    [Fact]
    public async Task It_hands_over_as_soon_as_the_hub_is_told_to_stop()
    {
        await StartAsync();
        _lifetime.Stopping.Cancel();

        (await _claim.GivenUp.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).ShouldBe(1);
    }

    /// <summary>From another build, for example.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Rooms":[],"MovedTo":{"a-room":"another"},"NewestConnections":{},"Another":1}""")]
    [InlineData("""{"Rooms":[null],"MovedTo":{"a-room":"another"},"NewestConnections":{}}""")]
    [InlineData("not even json")]
    public async Task What_can_not_be_read_is_left_out(string saved)
    {
        _claim.Saved = System.Text.Encoding.UTF8.GetBytes(saved);
        await StartAsync();

        _bus.SentRooms.ShouldBe(1);
        SavedRaces.FromBytes(_bus.Saved).ShouldSatisfyAllConditions(
            races => races.Rooms.ShouldBeEmpty(),
            races => races.MovedTo.ShouldBeEmpty());
    }

    [Fact]
    public async Task What_can_be_read_is_gone_on_with()
    {
        _claim.Saved = """{"Rooms":[],"MovedTo":{"a-room":"another"},"NewestConnections":{}}"""u8.ToArray();
        await StartAsync();

        SavedRaces.FromBytes(_bus.Saved).MovedTo.ShouldHaveSingleItem();
    }

    private Task StartAsync() => _service.StartAsync(TestContext.Current.CancellationToken);

    private async Task SecondsAsync(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            // It has to wait again before the clock goes on.
            await Task.Delay(100, TestContext.Current.CancellationToken);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        await Task.Delay(100, TestContext.Current.CancellationToken);
    }

    private sealed class Claim : IKeeperClaim
    {
        public bool IsTaken { get; set; }

        public bool Fails { get; set; }

        public byte[]? Saved { get; set; }

        public long Keeper { get; private set; }

        public int Renewals { get; private set; }

        public TaskCompletionSource<long> GivenUp { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<KeeperTurn?> TryTakeAsync() =>
            Fails ? throw new TimeoutException() : Task.FromResult(IsTaken ? null : new KeeperTurn(++Keeper, Saved));

        public Task<bool> RenewAsync(long keeper)
        {
            Renewals++;
            return Fails ? throw new TimeoutException() : Task.FromResult(!IsTaken && keeper == Keeper);
        }

        public Task GiveUpAsync(long keeper, SavedRaces races)
        {
            GivenUp.SetResult(keeper);
            return Task.CompletedTask;
        }
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public CancellationTokenSource Stopping { get; } = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => Stopping.Token;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => Stopping.Cancel();
    }
}
