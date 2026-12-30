using Microsoft.Extensions.Logging.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Collector.Tests;

/// <summary>
/// The collect loop's own contract: it dispatches what the source reports to whichever plugins
/// consume it, and keeps those plugins from being able to affect each other.
/// </summary>
/// <remarks>
/// Nothing here knows what a plugin does with an event. Where the telemetry ends up is the plugins'
/// business and is tested in their own suites — this suite exists to pin the loop's guarantees, which
/// is what every plugin relies on.
/// </remarks>
public class TelemetryCollectorServiceTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private static TelemetryCollectorService<FakeSample> CreateService(ITelemetrySource<FakeSample> source, params RecordingObserver[] observers) =>
        new(source,
            observers,
            observers,
            observers,
            NullLogger<TelemetryCollectorService<FakeSample>>.Instance);

    [Fact]
    public async Task Every_event_reaches_every_observer_that_consumes_it()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);

        var session = SessionInfoFactory.Create();
        var lap = new LapInfo { RecordingId = session.RecordingId, LapNumber = 1, LapTime = TimeSpan.FromMinutes(2), IsValid = true };
        var standings = new SessionStandings
        {
            RecordingId = session.RecordingId,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Drivers = [new DriverStanding { DisplayName = "A", SimDriverId = "A" }, new DriverStanding { DisplayName = "B", SimDriverId = "B" }],
        };

        var source = new ScriptedTelemetrySource(
        [
            new SessionStarted { Session = session, OccurredAtUtc = DateTimeOffset.UtcNow },
            new TelemetrySampleReceived<FakeSample> { Sample = FakeSample.Create(session.RecordingId, 0), OccurredAtUtc = DateTimeOffset.UtcNow },
            new StandingsUpdated { Standings = standings, OccurredAtUtc = DateTimeOffset.UtcNow },
            new LapCompleted { Lap = lap, OccurredAtUtc = DateTimeOffset.UtcNow },
            new SessionEnded { RecordingId = session.RecordingId, OccurredAtUtc = DateTimeOffset.UtcNow },
        ]);

        var first = new RecordingObserver("first");
        var second = new RecordingObserver("second");
        var service = CreateService(source, first, second);

        await service.StartAsync(cts.Token);
        await WaitForAsync(() => source.YieldedEventCount == 5, cts.Token);
        await service.StopAsync(cts.Token);

        string[] expected =
        [
            $"sessionStarted:{session.RecordingId}",
            "sample:0",
            "standings:2",
            "lapCompleted:1",
            $"sessionEnded:{session.RecordingId}",
        ];

        foreach (var observer in new[] { first, second })
        {
            observer.Calls.ShouldBe(expected, $"{observer.Name} should have seen every event, in order, and the end only once.");
        }
    }

    [Fact]
    public async Task An_observer_that_throws_does_not_stop_the_others_or_the_loop()
    {
        // The whole point of the plugin split: an ingest API outage must not take the live view down
        // with it, and a wedged hub must not stop archiving. Both are this test with different names.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);

        var session = SessionInfoFactory.Create();
        var source = new ScriptedTelemetrySource(
        [
            new SessionStarted { Session = session, OccurredAtUtc = DateTimeOffset.UtcNow },
            new TelemetrySampleReceived<FakeSample> { Sample = FakeSample.Create(session.RecordingId, 0), OccurredAtUtc = DateTimeOffset.UtcNow },
            new TelemetrySampleReceived<FakeSample> { Sample = FakeSample.Create(session.RecordingId, 1), OccurredAtUtc = DateTimeOffset.UtcNow },
        ]);

        var failing = new RecordingObserver("failing") { ThrowOn = "sessionStarted" };
        var healthy = new RecordingObserver("healthy");
        var service = CreateService(source, failing, healthy);

        await service.StartAsync(cts.Token);
        await WaitForAsync(() => source.YieldedEventCount == 3, cts.Token);
        await service.StopAsync(cts.Token);

        healthy.Calls.ShouldContain($"sessionStarted:{session.RecordingId}");
        healthy.Calls.ShouldContain("sample:0");
        healthy.Calls.ShouldContain("sample:1", "a failure in another plugin must not interrupt the stream.");

        failing.Calls.ShouldContain("sample:0", "the failing plugin keeps receiving later events too.");
    }

    [Fact]
    public async Task A_sample_observer_that_throws_does_not_stop_the_sample_reaching_the_others()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);

        var session = SessionInfoFactory.Create();
        var source = new ScriptedTelemetrySource(
        [
            new TelemetrySampleReceived<FakeSample> { Sample = FakeSample.Create(session.RecordingId, 0), OccurredAtUtc = DateTimeOffset.UtcNow },
        ]);

        var failing = new RecordingObserver("failing") { ThrowOn = "sample" };
        var healthy = new RecordingObserver("healthy");
        var service = CreateService(source, failing, healthy);

        await service.StartAsync(cts.Token);
        await WaitForAsync(() => source.YieldedEventCount == 1, cts.Token);
        await service.StopAsync(cts.Token);

        healthy.Calls.ShouldContain("sample:0");
    }

    [Fact]
    public async Task Connection_state_changes_are_logged_rather_than_dispatched()
    {
        // Connection state is the collector's own business. Forwarding it would make every plugin
        // implement a handler for something none of them acts on.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);

        var source = new ScriptedTelemetrySource(
        [
            new ConnectionStateChanged { State = ConnectionState.Connected, Reason = null, OccurredAtUtc = DateTimeOffset.UtcNow },
            new ConnectionStateChanged { State = ConnectionState.InSession, Reason = "a session started", OccurredAtUtc = DateTimeOffset.UtcNow },
        ]);

        var observer = new RecordingObserver("only");
        var service = CreateService(source, observer);

        await service.StartAsync(cts.Token);
        await WaitForAsync(() => source.YieldedEventCount == 2, cts.Token);
        await service.StopAsync(cts.Token);

        observer.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Stopping_the_collector_ends_the_session_that_is_going_on()
    {
        // Ctrl+C is how the collector is stopped, often with the game still in the session. The source says
        // nothing then, and a recording without an end can't be replayed.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);

        var session = SessionInfoFactory.Create();
        var lastSample = DateTimeOffset.UtcNow;
        var source = new ScriptedTelemetrySource(
        [
            new SessionStarted { Session = session, OccurredAtUtc = lastSample.AddMinutes(-1) },
            new TelemetrySampleReceived<FakeSample> { Sample = FakeSample.Create(session.RecordingId, 0), OccurredAtUtc = lastSample },
        ]);

        var failing = new RecordingObserver("failing") { ThrowOn = "sessionEnded" };
        var healthy = new RecordingObserver("healthy");
        var service = CreateService(source, failing, healthy);

        await service.StartAsync(cts.Token);
        await WaitForAsync(() => source.YieldedEventCount == 2, cts.Token);
        await service.StopAsync(cts.Token);

        healthy.Calls.ShouldBe([$"sessionStarted:{session.RecordingId}", "sample:0", $"sessionEnded:{session.RecordingId}"]);
        healthy.EndedAtUtc.ShouldBe(lastSample);
    }

    /// <summary>The timing goes on while nobody drives, and a recording may not end before the last of it.</summary>
    [Fact]
    public async Task Stopped_while_only_the_timing_goes_on_a_session_ends_with_the_last_of_that()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);
        var session = SessionInfoFactory.Create();
        var lastTiming = DateTimeOffset.UtcNow;
        var source = new ScriptedTelemetrySource(
        [
            new SessionStarted { Session = session, OccurredAtUtc = lastTiming.AddMinutes(-20) },
            new TelemetrySampleReceived<FakeSample> { Sample = FakeSample.Create(session.RecordingId, 0), OccurredAtUtc = lastTiming.AddMinutes(-19) },
            new StandingsUpdated
            {
                Standings = new SessionStandings { RecordingId = session.RecordingId, CapturedAtUtc = lastTiming, Drivers = [] },
                OccurredAtUtc = lastTiming,
            },
        ]);
        var observer = new RecordingObserver("only");
        var service = CreateService(source, observer);

        await service.StartAsync(cts.Token);
        await WaitForAsync(() => source.YieldedEventCount == 3, cts.Token);
        await service.StopAsync(cts.Token);

        observer.EndedAtUtc.ShouldBe(lastTiming);
    }

    private static async Task WaitForAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(10, cancellationToken);
        }
    }
}
