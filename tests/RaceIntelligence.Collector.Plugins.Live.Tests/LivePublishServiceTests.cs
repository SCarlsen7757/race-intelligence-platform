using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Collector.Plugins.Live.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Live.Contracts.Publish;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Live.Tests;

/// <summary>
/// Covers the publishing loop's reconnect behaviour. The hub is on the other side of a home
/// internet connection, so losing it is routine rather than exceptional — what matters is that the
/// collector recovers on its own, keeps the hub able to place the frames it receives, and never
/// interferes with archiving on the way.
/// </summary>
public sealed class LivePublishServiceTests
{
    private static IOptions<LiveOptions> Options() => Microsoft.Extensions.Options.Options.Create(new LiveOptions
    {
        ApiKey = "test",
        ReconnectDelay = TimeSpan.FromSeconds(1),
        MaxReconnectDelay = TimeSpan.FromSeconds(8),
    });

    private static LiveOutbox CreateOutbox() => new(NullLogger<LiveOutbox>.Instance);

    private static LivePublishService CreateService(
        LiveOutbox outbox,
        ILiveConnectionFactory factory,
        TimeProvider timeProvider) =>
        new(outbox, factory, Options(), timeProvider, NullLogger<LivePublishService>.Instance);

    [Fact]
    public async Task Publishes_what_the_outbox_holds()
    {
        var outbox = CreateOutbox();
        var connection = new RecordingLiveConnection();
        var factory = new StubConnectionFactory(() => connection);
        var service = CreateService(outbox, factory, TimeProvider.System);

        outbox.PublishSessionStarted(SessionInfoFactory.Create());

        await service.StartAsync(TestContext.Current.CancellationToken);
        await connection.WaitForSendsAsync(1);
        await service.StopAsync(TestContext.Current.CancellationToken);

        connection.Sent.ShouldHaveSingleItem().ShouldBeOfType<LiveSessionFrame>();
    }

    /// <summary>
    /// The regression this guards: a hub learns which session a client is publishing from the
    /// announcement carried on that socket. A reconnect mid-race that did not re-announce would
    /// deliver standings for a session the new connection has never been told about, and the room
    /// would never appear.
    /// </summary>
    [Fact]
    public async Task Re_announces_the_current_session_on_every_new_connection()
    {
        var outbox = CreateOutbox();
        var first = new RecordingLiveConnection { FailAfterSends = 1 };
        var second = new RecordingLiveConnection();

        var connections = new Queue<RecordingLiveConnection>([first, second]);
        var factory = new StubConnectionFactory(connections.Dequeue);

        var time = new FakeTimeProvider();
        var service = CreateService(outbox, factory, time);

        var session = SessionInfoFactory.Create();
        outbox.PublishSessionStarted(session);

        await service.StartAsync(TestContext.Current.CancellationToken);

        // The first connection takes the announcement.
        await first.WaitForSendsAsync(1);
        first.Sent[0].ShouldBeOfType<LiveSessionFrame>();

        // Publishing again is what makes the loop attempt the send that fails — without it the
        // pump simply parks waiting for work and the socket is never exercised.
        outbox.PublishStandings(new Core.Sessions.SessionStandings
        {
            RecordingId = session.RecordingId,
            CapturedAtUtc = DateTimeOffset.UnixEpoch,
            Drivers = [],
        });

        // Advance past the backoff so the loop reconnects.
        await AdvanceUntilAsync(time, () => second.Sent.Count >= 1);
        await service.StopAsync(TestContext.Current.CancellationToken);

        // The second connection was told about the session without anyone re-publishing it — the
        // announcement outlived the connection that originally carried it.
        second.Sent.ShouldNotBeEmpty();
        second.Sent[0].ShouldBeOfType<LiveSessionFrame>().RecordingId.ShouldBe(session.RecordingId);
    }

    [Fact]
    public async Task Keeps_reconnecting_after_a_failure_to_connect()
    {
        var outbox = CreateOutbox();
        var connection = new RecordingLiveConnection();
        int attempts = 0;

        var factory = new StubConnectionFactory(() =>
        {
            // Fail the first two attempts outright, as an unreachable hub would.
            if (Interlocked.Increment(ref attempts) <= 2)
            {
                throw new IOException("the hub is unreachable.");
            }

            return connection;
        });

        var time = new FakeTimeProvider();
        var service = CreateService(outbox, factory, time);

        outbox.PublishSessionStarted(SessionInfoFactory.Create());

        await service.StartAsync(TestContext.Current.CancellationToken);
        await AdvanceUntilAsync(time, () => connection.Sent.Count >= 1);
        await service.StopAsync(TestContext.Current.CancellationToken);

        attempts.ShouldBeGreaterThanOrEqualTo(3);
        connection.Sent[0].ShouldBeOfType<LiveSessionFrame>();
    }

    /// <summary>
    /// Backoff is capped so a hub that was down for an hour is picked back up within the ceiling of
    /// returning, rather than after a delay that has grown past the length of the race.
    /// </summary>
    [Fact]
    public async Task The_wait_between_attempts_doubles_up_to_the_ceiling()
    {
        var waits = await WaitsAsync(() => throw new IOException("down."), lasts: TimeSpan.Zero);

        waits.ShouldBe([1, 2, 4, 8, 8]);
    }

    /// <summary>
    /// The hub accepts the socket before it reads who is there. A collector that is not welcome would otherwise
    /// come back every second for as long as it runs.
    /// </summary>
    [Fact]
    public async Task The_wait_also_grows_when_the_hub_takes_the_connection_and_then_refuses_it()
    {
        var waits = await WaitsAsync(
            () => RecordingLiveConnection.ClosedBecause("This driver may not publish this simulator."), lasts: TimeSpan.Zero);

        waits.ShouldBe([1, 2, 4, 8, 8]);
    }

    [Fact]
    public async Task The_wait_starts_over_after_a_connection_that_held()
    {
        var waits = await WaitsAsync(() => new RecordingLiveConnection(), lasts: TimeSpan.FromMinutes(1));

        waits.ShouldBe([1, 1, 1, 1, 1]);
    }

    [Fact]
    public async Task What_the_hub_says_when_it_closes_is_in_the_log()
    {
        var log = new CapturingLogger<LivePublishService>();
        var service = new LivePublishService(
            CreateOutbox(),
            new StubConnectionFactory(() => RecordingLiveConnection.ClosedBecause("This driver may not publish this simulator.")),
            Options(), new FakeTimeProvider(), log);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => log.Entries.Count > 0);
        await service.StopAsync(TestContext.Current.CancellationToken);

        log.Entries[0].Message.ShouldContain("This driver may not publish this simulator.");
    }

    [Fact]
    public async Task A_connection_that_broke_is_not_called_closed_by_the_hub()
    {
        var log = new CapturingLogger<LivePublishService>();
        var service = new LivePublishService(
            CreateOutbox(),
            new StubConnectionFactory(() =>
            {
                var connection = new RecordingLiveConnection();
                connection.Break(new IOException("no answer to a ping"));
                return connection;
            }),
            Options(), new FakeTimeProvider(), log);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => log.Entries.Count > 0);
        await service.StopAsync(TestContext.Current.CancellationToken);

        log.Entries[0].Message.ShouldStartWith("The live publishing connection failed.");
    }

    /// <summary>Closing can take two seconds of its own.</summary>
    [Fact]
    public async Task The_time_it_takes_to_close_does_not_count_as_holding()
    {
        FakeTimeProvider? clock = null;
        var waits = await WaitsAsync(
            () => RecordingLiveConnection.ClosedBecause("No.", whileClosing: () => clock!.Advance(TimeSpan.FromSeconds(6))),
            lasts: TimeSpan.Zero, time => clock = time);

        waits.ShouldBe([1, 2, 4, 8, 8]);
    }

    /// <summary>The first five waits, in seconds, when each connection lasts as long as said.</summary>
    private static async Task<IReadOnlyList<double>> WaitsAsync(
        Func<RecordingLiveConnection> connect, TimeSpan lasts, Action<FakeTimeProvider>? withClock = null)
    {
        var time = new WaitsTimeProvider();
        withClock?.Invoke(time);
        RecordingLiveConnection? open = null;
        var service = CreateService(CreateOutbox(), new StubConnectionFactory(() => open = connect()), time);

        await service.StartAsync(TestContext.Current.CancellationToken);
        for (int i = 1; i <= 5; i++)
        {
            if (lasts > TimeSpan.Zero)
            {
                await WaitUntilAsync(() => open is { IsWatched: true });
                time.Advance(lasts);
                var ends = open!;
                open = null;
                ends.Close(reason: null);
            }

            await WaitUntilAsync(() => time.Waits.Count == i);
            time.Advance(time.Waits[^1]);
        }

        await service.StopAsync(TestContext.Current.CancellationToken);
        return [.. time.Waits.Take(5).Select(wait => wait.TotalSeconds)];
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(1, limit.Token);
        }
    }

    /// <summary>Remembers how long it was asked to wait.</summary>
    private sealed class WaitsTimeProvider : FakeTimeProvider
    {
        private readonly ConcurrentQueue<TimeSpan> _waits = [];

        public IReadOnlyList<TimeSpan> Waits => [.. _waits];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _waits.Enqueue(dueTime);
            return timer;
        }
    }

    /// <summary>
    /// Pumps the fake clock until <paramref name="condition"/> holds, so a test never depends on
    /// real elapsed time. Fails rather than hanging if the loop never gets there.
    /// </summary>
    private static async Task AdvanceUntilAsync(
        FakeTimeProvider time,
        Func<bool> condition,
        int maxIterations = 200)
    {
        for (int i = 0; i < maxIterations; i++)
        {
            if (condition())
            {
                return;
            }

            time.Advance(TimeSpan.FromSeconds(1));

            // Let the service's continuation run before checking again — Advance only releases the
            // timer, it does not run the task that was waiting on it.
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        condition().ShouldBeTrue("the publish loop never reached the expected state.");
    }

    /// <summary>Hands out pre-built connections, or throws, so a test can script a flaky hub.</summary>
    private sealed class StubConnectionFactory(Func<ILiveConnection> connect) : ILiveConnectionFactory
    {
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        public Task<ILiveConnection> ConnectAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _attempts);
            return Task.FromResult(connect());
        }
    }

    /// <summary>Records what was sent, and can fail partway through to model a dropped socket.</summary>
    private sealed class RecordingLiveConnection : ILiveConnection
    {
        private readonly List<LivePublisherMessage> _sent = [];
        private readonly Lock _gate = new();
        private readonly TaskCompletionSource<string?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static RecordingLiveConnection ClosedBecause(string reason, Action? whileClosing = null)
        {
            var connection = new RecordingLiveConnection { OnDispose = whileClosing };
            connection.Close(reason);
            return connection;
        }

        public Task<string?> Closed
        {
            get
            {
                IsWatched = true;
                return _closed.Task;
            }
        }

        /// <summary>Whether the service has got it.</summary>
        public bool IsWatched { get; private set => Volatile.Write(ref field, value); }

        public void Break(Exception reason) => _closed.TrySetException(reason);

        /// <summary>Runs while it is closing.</summary>
        public Action? OnDispose { get; init; }

        public void Close(string? reason) => _closed.TrySetResult(reason);

        /// <summary>Fail every send after this many have succeeded. Null never fails.</summary>
        public int? FailAfterSends { get; init; }

        public IReadOnlyList<LivePublisherMessage> Sent
        {
            get
            {
                lock (_gate)
                {
                    return [.. _sent];
                }
            }
        }

        public ValueTask SendAsync(LivePublisherMessage message, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (FailAfterSends is { } limit && _sent.Count >= limit)
                {
                    throw new IOException("the connection dropped.");
                }

                _sent.Add(message);
            }

            return ValueTask.CompletedTask;
        }

        public async Task WaitForSendsAsync(int count)
        {
            for (int i = 0; i < 200 && Sent.Count < count; i++)
            {
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }

            Sent.Count.ShouldBeGreaterThanOrEqualTo(count, "the publish loop did not send what was expected.");
        }

        public ValueTask DisposeAsync()
        {
            OnDispose?.Invoke();
            return ValueTask.CompletedTask;
        }
    }
}
