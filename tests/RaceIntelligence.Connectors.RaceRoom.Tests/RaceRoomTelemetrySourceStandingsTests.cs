using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>
/// Drives the real state machine and asserts when <see cref="StandingsUpdated"/> is and is not
/// emitted. The gating matters more than the contents: standings read from a frozen menu frame
/// describe the moment the driver pressed escape, and republishing them would show a race still
/// unfolding while nothing is moving — the live-view form of the session-fragmentation bug that
/// <see cref="ConnectionState.SessionSuspended"/> exists to prevent.
/// </summary>
public class RaceRoomTelemetrySourceStandingsTests
{
    private static readonly RaceRoomConnectorOptions FastOptions = new()
    {
        PollInterval = TimeSpan.FromMilliseconds(2),
        ReconnectDelay = TimeSpan.FromMilliseconds(5),
        StaleFrameTimeout = TimeSpan.FromMinutes(5),
        MaxSuspendDuration = TimeSpan.FromMinutes(5),
        SessionStartDebounce = TimeSpan.Zero,

        // Read the field on every poll, so a test does not have to wait out a rate limit to see
        // the next snapshot. The default rate is a bandwidth decision, not a behavioural one.
        StandingsInterval = TimeSpan.Zero,
    };

    private static R3EDriverData[] Field() =>
    [
        new R3EDriverDataBuilder().WithName("Kimi").WithUserId(4242).WithPlace(1, 1).WithLapProgress(3, 0.5f, 2).Build(),
        new R3EDriverDataBuilder().WithName("Rival").WithUserId(99).WithPlace(2, 2).WithLapProgress(3, 0.4f, 2).Build(),
    ];

    private static byte[] OnTrackFrame(int ticks, int completedLaps = 0) =>
        new R3ESharedRawBuilder()
            .InRaceSession("Test Track", "Test Layout")
            .WithTicks(ticks)
            .WithCompletedLaps(completedLaps)
            .Configure((ref R3ESharedRaw r) => r.VehicleInfo.UserId = 4242)
            .WithDrivers(Field())
            .BuildBytes();

    private static byte[] SuspendedFrame(int ticks, int completedLaps = 0) =>
        new R3ESharedRawBuilder()
            .InRaceSession("Test Track", "Test Layout")
            .InSessionMenu()
            .WithTicks(ticks)
            .WithCompletedLaps(completedLaps)
            .Configure((ref R3ESharedRaw r) => r.VehicleInfo.UserId = 4242)
            .WithDrivers(Field())
            .BuildBytes();

    /// <summary>Advances until the next event of the requested type, tolerating samples in between.</summary>
    private static async Task<TEvent> NextSkippingSamplesAsync<TEvent>(IAsyncEnumerator<TelemetryEvent<RaceRoomReading>> enumerator)
        where TEvent : class
    {
        while (await enumerator.MoveNextAsync())
        {
            if (enumerator.Current.Value is TEvent match)
            {
                return match;
            }
        }

        throw new ShouldAssertException(
            $"the event stream ended before a {typeof(TEvent).Name} was produced.");
    }

    [Fact]
    public async Task An_on_track_session_publishes_the_whole_field()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().BuildBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator);
        view.SetFrame(OnTrackFrame(ticks: 100));

        var standings = await NextSkippingSamplesAsync<StandingsUpdated>(enumerator);

        standings.Standings.Drivers.Count.ShouldBe(2);
        standings.Standings.Drivers.Select(d => d.DisplayName).ShouldBe(["Kimi", "Rival"]);
        standings.Standings.Drivers[0].Position.ShouldBe(1);

        standings.Standings.Drivers.Select(d => d.SimDriverId).ShouldBe(["4242", "99"]);
        standings.Standings.RecordingId.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task No_standings_are_published_while_the_session_is_suspended()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().BuildBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator);
        view.SetFrame(OnTrackFrame(ticks: 100));
        var firstStandings = await NextSkippingSamplesAsync<StandingsUpdated>(enumerator);
        var recordingId = firstStandings.Standings.RecordingId;

        // The driver opens the in-session menu. The block keeps serving the same field forever.
        view.SetFrame(SuspendedFrame(ticks: 101));

        var suspended = await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator);
        suspended.State.ShouldBe(ConnectionState.SessionSuspended);

        // Back on track. Every event between the suspension and the resume must be asserted
        // individually — draining with a "skip until you find X" helper would discard exactly the
        // StandingsUpdated this test exists to catch and pass whether or not the bug is present.
        var next = enumerator.MoveNextAsync().AsTask();
        await view.WaitForPollsAsync(10, cts.Token);
        next.IsCompleted.ShouldBeFalse("nothing may be published while the session is suspended.");
        view.SetFrame(OnTrackFrame(ticks: 102));

        ConnectionStateChanged resumed;
        while (true)
        {
            (await next).ShouldBeTrue("the stream ended before the session resumed.");

            enumerator.Current.Value.ShouldNotBeOfType<StandingsUpdated>(
                "no standings may be published while the session is suspended — a frozen menu frame "
                + "describes the moment the driver pressed escape, not the moment it was read.");

            if (enumerator.Current.Value is ConnectionStateChanged transition)
            {
                resumed = transition;
                break;
            }

            next = enumerator.MoveNextAsync().AsTask();
        }

        resumed.State.ShouldBe(ConnectionState.InSession);

        // Same session, not a new one — standings must not re-key onto a fresh session id.
        var afterResume = await NextSkippingSamplesAsync<StandingsUpdated>(enumerator);
        afterResume.Standings.RecordingId.ShouldBe(recordingId);
    }

    [Fact]
    public async Task Standings_can_be_switched_off_entirely()
    {
        var options = FastOptions with { StandingsInterval = Timeout.InfiniteTimeSpan };

        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().BuildBytes());
        await using var source = new RaceRoomTelemetrySource(options, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator);
        view.SetFrame(OnTrackFrame(ticks: 100));

        // Let the session actually start on the lap-zero frame before advancing the lap counter —
        // setting both frames back to back would have the session begin on lap 1 and never see it
        // complete.
        await NextSkippingSamplesAsync<SessionStarted>(enumerator);
        view.SetFrame(OnTrackFrame(ticks: 101, completedLaps: 1));

        // Samples keep flowing; a lap completing proves the state machine ran many ticks with a
        // populated field and never produced standings.
        await AssertNoStandingsBeforeLapCompletesAsync(enumerator);
    }

    [Fact]
    public async Task A_session_with_no_field_reported_publishes_nothing_rather_than_an_empty_tower()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().BuildBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator);

        // An on-track frame carrying no driver array at all — num_cars is zero.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Test Track", "Test Layout")
            .WithTicks(100)
            .BuildBytes());

        await NextSkippingSamplesAsync<SessionStarted>(enumerator);

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Test Track", "Test Layout")
            .WithTicks(101)
            .WithCompletedLaps(1)
            .BuildBytes());

        await AssertNoStandingsBeforeLapCompletesAsync(enumerator);
    }

    /// <summary>A session is somebody's, so without an id there is none. The log says why, and never whose id it is.</summary>
    [Fact]
    public async Task Without_an_id_of_the_player_nothing_starts_and_the_log_says_so_once()
    {
        var log = new Logged();
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().BuildBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions with { DriverIdWait = TimeSpan.FromMilliseconds(20) }, () => view, log);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator);

        var next = enumerator.MoveNextAsync().AsTask();
        // Another session has the same problem, and somebody who only reads the last lines has to see it too.
        for (var tick = 100; log.Lines.Count < 2 || tick < 200; tick++)
        {
            view.SetFrame(new R3ESharedRawBuilder()
                .InRaceSession(log.Lines.IsEmpty ? "Practice Track" : "Test Track", "Test Layout").WithTicks(tick).WithDrivers(Field())
                .Configure((ref R3ESharedRaw raw) => raw.Player.UserId = -1)
                .BuildBytes());
            await Task.Delay(1, cts.Token);
        }

        next.IsCompleted.ShouldBeFalse();
        log.Lines.Count.ShouldBe(2);
        log.Lines.ShouldAllBe(line => line.Contains("no id for you"));

        view.SetFrame(OnTrackFrame(ticks: 1_000_000));
        (await next).ShouldBeTrue();
        (await NextSkippingSamplesAsync<SessionStarted>(enumerator)).Session.SimDriverId.ShouldBe("4242");
        await NextSkippingSamplesAsync<StandingsUpdated>(enumerator);
        await NextSkippingSamplesAsync<StandingsUpdated>(enumerator);
        log.Lines.Count.ShouldBe(3);
        log.Lines.Last().ShouldBe("The game gives 2 cars: 2 players, 0 computer drivers, 0 left out.");
        log.Lines.ShouldAllBe(line => !line.Contains("4242"));
    }

    private sealed class Logged : ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception));
    }

    /// <summary>
    /// Drains events until a lap completes, failing on any <see cref="StandingsUpdated"/> along the
    /// way. A completed lap is the marker for "the state machine has run a good many ticks", which
    /// is what makes the absence of standings meaningful rather than merely early.
    /// </summary>
    private static async Task AssertNoStandingsBeforeLapCompletesAsync(IAsyncEnumerator<TelemetryEvent<RaceRoomReading>> enumerator)
    {
        while (await enumerator.MoveNextAsync())
        {
            enumerator.Current.Value.ShouldNotBeOfType<StandingsUpdated>();
            if (enumerator.Current.Value is LapCompleted)
            {
                return;
            }
        }

        throw new ShouldAssertException("the event stream ended before a lap completed.");
    }
}
