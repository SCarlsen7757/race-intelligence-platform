using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>
/// Drives the real <see cref="RaceRoomTelemetrySource"/> through a scripted sequence of raw
/// snapshots via <see cref="FakeSharedMemoryView"/> and asserts the exact emitted
/// <see cref="TelemetryEvent{TSample}"/> sequence. These are the most important behavioral tests in this
/// project: the layout/mapper tests only prove individual fields translate correctly, but the
/// state machine is what turns a stream of polls into session/lap/connection lifecycle events.
/// </summary>
public class RaceRoomTelemetrySourceStateMachineTests
{
    // Kept short so tests run fast; a timed-out CancellationToken (not these) is what protects
    // against a genuinely hung state machine.
    private static readonly RaceRoomConnectorOptions FastOptions = new()
    {
        PollInterval = TimeSpan.FromMilliseconds(2),
        ReconnectDelay = TimeSpan.FromMilliseconds(5),

        // Deliberately long: every test except the frozen-frame one drives the tick counter
        // forward itself, and must never trip the stale-frame (game exited) check by accident.
        StaleFrameTimeout = TimeSpan.FromMinutes(5),
        MaxSuspendDuration = TimeSpan.FromMinutes(5),

        // Start on the first qualifying frame. Tests here script frames one at a time and would
        // otherwise spend the debounce window on every session start; the debounce has its own
        // test below.
        SessionStartDebounce = TimeSpan.Zero,
    };

    /// <summary>Advances the enumerator once and asserts the event produced is of the expected type.</summary>
    private static async Task<TEvent> NextAsync<TEvent>(IAsyncEnumerator<TelemetryEvent<RaceRoomReading>> enumerator)
        where TEvent : class
    {
        bool moved = await enumerator.MoveNextAsync();
        moved.ShouldBeTrue("expected another TelemetryEvent but the stream ended -- the state machine likely hung, diverged, or the test's CancellationToken expired.");
        return enumerator.Current.Value.ShouldBeOfType<TEvent>();
    }

    /// <summary>
    /// Advances until the next event of <typeparamref name="TEvent"/>, skipping over the steady
    /// stream of telemetry samples a live poll loop produces in between. Any
    /// other event type is a divergence and fails the test.
    /// </summary>
    private static async Task<TEvent> NextSkippingSamplesAsync<TEvent>(IAsyncEnumerator<TelemetryEvent<RaceRoomReading>> enumerator)
        where TEvent : class
    {
        while (await enumerator.MoveNextAsync())
        {
            if (enumerator.Current.Value is TEvent match)
            {
                return match;
            }

            enumerator.Current.Value.ShouldBeOfType<TelemetrySampleReceived<RaceRoomReading>>(
                $"only telemetry samples may appear before the expected {typeof(TEvent).Name}.");
        }

        throw new ShouldAssertException(
            $"the event stream ended before a {typeof(TEvent).Name} was produced -- the state machine likely hung or the test's CancellationToken expired.");
    }

    [Fact]
    public async Task FullSessionLifecycle_EmitsExpectedEventSequence()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        // 1. Disconnected -> Connected (the fake's version header is valid, sim is "running").
        var connected = await NextAsync<ConnectionStateChanged>(enumerator);
        connected.State.ShouldBe(ConnectionState.Connected);

        // 2. Leaving menus into a race session -> InSession, SessionStarted, first sample.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Test Track", "Test Layout")
            .WithTicks(100)
            .WithSimulationTime(2.5)
            .WithCompletedLaps(0)
            .Build()
            .ToBytes());

        var toInSession = await NextAsync<ConnectionStateChanged>(enumerator);
        toInSession.State.ShouldBe(ConnectionState.InSession);

        var sessionStarted = await NextAsync<SessionStarted>(enumerator);
        sessionStarted.Session.TrackName.ShouldBe("Test Track");
        sessionStarted.Session.LayoutName.ShouldBe("Test Layout");
        Guid recordingId = sessionStarted.Session.RecordingId;

        var firstSample = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        firstSample.Sample.RecordingId.ShouldBe(recordingId);
        firstSample.Sample.SequenceNumber.ShouldBe(0L);

        // 3. Several ticks with advancing game_simulation_ticks -> one TelemetrySampleReceived
        // each, with a monotonically increasing sequence number.
        for (int i = 1; i <= 3; i++)
        {
            view.SetFrame(new R3ESharedRawBuilder()
                .InRaceSession("Test Track", "Test Layout")
                .WithTicks(100 + (i * 10))
                .WithSimulationTime(2.5 + (i * 0.1))
                .WithCompletedLaps(0)
                .Build()
                .ToBytes());

            var sample = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
            sample.Sample.RecordingId.ShouldBe(recordingId);
            sample.Sample.SequenceNumber.ShouldBe(i);
        }

        // 4. completed_laps advances -> TelemetrySampleReceived followed by LapCompleted.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Test Track", "Test Layout")
            .WithTicks(200)
            .WithSimulationTime(3.0)
            .WithCompletedLaps(1)
            .Build()
            .ToBytes());

        var sampleWithLap = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        sampleWithLap.Sample.SequenceNumber.ShouldBe(4L);

        var lapCompleted = await NextAsync<LapCompleted>(enumerator);
        lapCompleted.Lap.RecordingId.ShouldBe(recordingId);
        lapCompleted.Lap.LapNumber.ShouldBe(1);
        lapCompleted.Lap.IsValid.ShouldBeTrue(
            "a clean on-track lap must be reported as valid -- this went unnoticed while the builder defaulted prev_lap_valid to -1 (N/A).");

        // 5. Back to menus -> the session is suspended, not ended. A menu frame cannot be told
        // apart from a mid-session pause, so the session stays open until something unambiguous
        // happens.
        view.SetFrame(new R3ESharedRawBuilder().InMenus().Build().ToBytes());

        var suspended = await NextAsync<ConnectionStateChanged>(enumerator);
        suspended.State.ShouldBe(ConnectionState.SessionSuspended);

        // 6. Loading a different session is unambiguous, so the previous one is closed out here.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Other Track", "Other Layout")
            .WithTicks(1000)
            .Build()
            .ToBytes());

        var sessionEnded = await NextAsync<SessionEnded>(enumerator);
        sessionEnded.RecordingId.ShouldBe(recordingId);

        var backToConnected = await NextAsync<ConnectionStateChanged>(enumerator);
        backToConnected.State.ShouldBe(ConnectionState.Connected);
    }

    [Fact]
    public async Task InSessionMenu_SuspendsAndResumesTheSameSession()
    {
        // The bug this guards: RaceRoom sets game_in_menus for its in-session (ESC) menu, not only
        // for the main menu. Treating that as a session boundary ended the session and minted a new
        // id every time the driver paused, so one qualifying session was stored as six -- and every
        // lap completed while the menu was open was dropped, because restarting re-based the lap
        // counter against the game's current completed_laps.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(100)
            .WithCompletedLaps(2)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var started = await NextAsync<SessionStarted>(enumerator);
        Guid recordingId = started.Session.RecordingId;

        var firstSample = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        firstSample.Sample.SequenceNumber.ShouldBe(0L);

        // The driver presses ESC. Everything else about the frame still describes the session.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .InSessionMenu()
            .WithTicks(100)
            .WithCompletedLaps(2)
            .Build()
            .ToBytes());

        var suspended = await NextAsync<ConnectionStateChanged>(enumerator);
        suspended.State.ShouldBe(ConnectionState.SessionSuspended);
        suspended.Reason.ShouldNotBeNull();

        // Back on track, with the game having credited a lap while the menu was open.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(160)
            .WithCompletedLaps(3)
            .WithPreviousLap(88.25f, prevLapValid: 1)
            .Build()
            .ToBytes());

        var resumed = await NextAsync<ConnectionStateChanged>(enumerator);
        resumed.State.ShouldBe(
            ConnectionState.InSession,
            "leaving a menu must resume the suspended session, not start a new one.");

        var afterResume = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        afterResume.Sample.RecordingId.ShouldBe(recordingId, "the resumed session must keep its id.");
        afterResume.Sample.SequenceNumber.ShouldBe(1L, "sequence numbering must continue across a suspension, not restart.");

        var lap = await NextAsync<LapCompleted>(enumerator);
        lap.Lap.RecordingId.ShouldBe(recordingId);
        lap.Lap.LapNumber.ShouldBe(3, "a lap completed while the menu was open must still be reported on resume.");
        lap.Lap.LapTime.ShouldBe(TimeSpan.FromSeconds(88.25));
    }

    [Fact]
    public async Task Replay_SuspendsAndResumesTheSameSession()
    {
        // A replay is not a stale frame, it is a convincing lie: the block keeps publishing lap
        // times, pedal inputs and positions for the car being replayed, and nothing about the frame
        // says it already happened. Collected, it files replay laps in the archive as real ones and
        // puts a race engineer in front of a timing tower for a race that is already over.
        //
        // It is suspended rather than ended because RaceRoom can start a replay from the in-session
        // menu and return to the same session afterwards -- the same reason a menu suspends.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(100)
            .WithCompletedLaps(2)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var started = await NextAsync<SessionStarted>(enumerator);
        Guid recordingId = started.Session.RecordingId;

        var firstSample = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        firstSample.Sample.SequenceNumber.ShouldBe(0L);

        // The driver watches a replay. The frame still looks like an on-track race session in every
        // other respect -- no menu, a real session type, a green phase.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .InReplay()
            .WithTicks(120)
            .WithCompletedLaps(2)
            .Build()
            .ToBytes());

        var suspended = await NextAsync<ConnectionStateChanged>(enumerator);
        suspended.State.ShouldBe(
            ConnectionState.SessionSuspended,
            "a replay must suspend the session rather than being collected as live driving.");
        suspended.Reason.ShouldNotBeNull();

        // Back to driving, with the game having credited a lap while the replay was open.
        byte[] Driving(int ticks) => new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(ticks)
            .WithCompletedLaps(3)
            .WithPreviousLap(91.5f, prevLapValid: 1)
            .Build()
            .ToBytes();
        view.SetFrame(Driving(160));
        var next = enumerator.MoveNextAsync().AsTask();
        await view.WaitForPollsAsync(2, cts.Token);
        next.IsCompleted.ShouldBeFalse("the first frame can still be half of the replay, and says nothing new to the log.");
        view.SetFrame(Driving(170));

        (await next).ShouldBeTrue();
        var resumed = enumerator.Current.Value.ShouldBeOfType<ConnectionStateChanged>();
        resumed.State.ShouldBe(
            ConnectionState.InSession,
            "leaving a replay must resume the suspended session, not start a new one.");

        var afterResume = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        afterResume.Sample.RecordingId.ShouldBe(recordingId, "the resumed session must keep its id.");
        afterResume.Sample.SequenceNumber.ShouldBe(
            1L,
            "no sample may be published while a replay is running, so numbering continues from the last live frame.");

        var lap = await NextAsync<LapCompleted>(enumerator);
        lap.Lap.RecordingId.ShouldBe(recordingId);
        lap.Lap.LapNumber.ShouldBe(3, "a lap completed while the replay was open must still be reported on resume.");
        lap.Lap.LapTime.ShouldBe(TimeSpan.FromSeconds(91.5));
    }

    private const int Me = 4242;

    /// <summary>The player's own car, in slot 0.</summary>
    private static R3ESharedRawBuilder OwnCar(int ticks, int completedLaps = 0) => new R3ESharedRawBuilder()
        .InRaceSession("Track", "Layout")
        .WithPlayerName("Me")
        .WithTicks(ticks)
        .WithCompletedLaps(completedLaps)
        .Configure((ref R3ESharedRaw raw) => (raw.VehicleInfo.UserId, raw.VehicleInfo.SlotId, raw.VehicleInfo.ModelId) = (Me, 0, 11));

    /// <summary>
    /// The game says that it is in a menu while somebody watches another car, but only that would keep it out. Its laps
    /// must not count as the player's, whether it has more of them or fewer.
    /// </summary>
    [Theory]
    [InlineData(99, 7)]
    [InlineData(99, 0)]
    [InlineData(null, 7)]
    [InlineData(null, 0)]
    public async Task Another_car_is_never_recorded_and_the_same_session_goes_on_afterwards(int? userId, int completedLaps)
    {
        var view = new FakeSharedMemoryView(OwnCar(100, 2).Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        view.SetFrame(OwnCar(110, 2).Build().ToBytes());
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var recordingId = (await NextAsync<SessionStarted>(enumerator)).Session.RecordingId;
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        view.SetFrame(OwnCar(110, 2).Watching(slot: 3, "Somebody", userId, completedLaps).Build().ToBytes());

        var suspended = await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator);
        suspended.State.ShouldBe(ConnectionState.SessionSuspended);
        suspended.Reason.ShouldNotBeNull().ShouldContain("another car");
        var next = enumerator.MoveNextAsync().AsTask();
        await view.WaitForPollsAsync(10, cts.Token);
        next.IsCompleted.ShouldBeFalse("nothing of another car may be published.");

        view.SetFrame(OwnCar(500, 2).Build().ToBytes());
        await view.WaitForPollsAsync(2, cts.Token);
        view.SetFrame(OwnCar(510, 2).Build().ToBytes());
        (await next).ShouldBeTrue();
        enumerator.Current.Value.ShouldBeOfType<ConnectionStateChanged>().State.ShouldBe(ConnectionState.InSession);
        (await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator)).Sample.RecordingId.ShouldBe(recordingId);

        view.SetFrame(OwnCar(600, 3).Build().ToBytes());
        (await NextSkippingSamplesAsync<LapCompleted>(enumerator)).Lap.LapNumber.ShouldBe(3);
    }

    /// <summary>The clock is 0 while another car is watched. If that were remembered, no restart could be seen after it.</summary>
    [Fact]
    public async Task A_restart_while_another_car_is_watched_begins_a_new_session()
    {
        var view = new FakeSharedMemoryView(OwnCar(100).Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        view.SetFrame(OwnCar(110).Build().ToBytes());
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var recordingId = (await NextAsync<SessionStarted>(enumerator)).Session.RecordingId;

        view.SetFrame(OwnCar(110).Watching(slot: 3, "Somebody", 99, completedLaps: 0).Build().ToBytes());
        (await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator)).State.ShouldBe(ConnectionState.SessionSuspended);

        view.SetFrame(OwnCar(50).Build().ToBytes());
        var next = enumerator.MoveNextAsync().AsTask();
        await view.WaitForPollsAsync(2, cts.Token);
        view.SetFrame(OwnCar(60).Build().ToBytes());

        (await next).ShouldBeTrue();
        enumerator.Current.Value.ShouldBeOfType<SessionEnded>().RecordingId.ShouldBe(recordingId);
        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        view.SetFrame(OwnCar(70).Build().ToBytes()); // A session only starts while the clock runs.
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        (await NextAsync<SessionStarted>(enumerator)).Session.RecordingId.ShouldNotBe(recordingId);
    }

    /// <summary>
    /// The game writes the block while it is read. When it goes back from a computer driver to the player, a frame can have
    /// the id and the clock of the player already, and still the laps of the other.
    /// </summary>
    [Fact]
    public async Task A_frame_that_is_half_of_a_watched_car_is_not_recorded()
    {
        var view = new FakeSharedMemoryView(OwnCar(100, 2).Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        view.SetFrame(OwnCar(110, 2).Build().ToBytes());
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);
        view.SetFrame(OwnCar(110, 2).Watching(slot: 3, "Somebody", userId: null, completedLaps: 7).Build().ToBytes());
        (await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator)).State.ShouldBe(ConnectionState.SessionSuspended);

        // Read more than once, as the game can be held up in the middle of writing.
        var player = OwnCar(500).Build().Player;
        view.SetFrame(OwnCar(500).Watching(slot: 3, "Somebody", userId: null, completedLaps: 7)
            .Configure((ref R3ESharedRaw raw) => raw.Player = player).Build().ToBytes());
        var next = enumerator.MoveNextAsync().AsTask();
        await view.WaitForPollsAsync(10, cts.Token);
        next.IsCompleted.ShouldBeFalse("half of another car may not be published.");
        view.SetFrame(OwnCar(510, 2).WithSpeed(10f).Build().ToBytes());

        (await next).ShouldBeTrue();
        enumerator.Current.Value.ShouldBeOfType<ConnectionStateChanged>().State.ShouldBe(ConnectionState.InSession);

        // Two samples without a lap between them, as the laps of a frame come right after its sample.
        (await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator)).Sample.Sample.Speed.ShouldBe(10f);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        view.SetFrame(OwnCar(600, 3).Build().ToBytes());
        (await NextSkippingSamplesAsync<LapCompleted>(enumerator)).Lap.LapNumber.ShouldBe(3);
    }

    /// <summary>Only a car that was watched makes the source wait. After a pause, the first frame counts.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task A_lap_that_only_one_frame_after_a_pause_shows_is_kept(int cars)
    {
        var field = Enumerable.Range(1, cars)
            .Select(slot => new R3EDriverDataBuilder().WithName($"Driver {slot}").WithSlotId(slot).WithUserId(100 + slot).Build()).ToArray();
        var view = new FakeSharedMemoryView(OwnCar(100, 2).Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        view.SetFrame(OwnCar(110, 2).Build().ToBytes());
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);
        view.SetFrame(OwnCar(110, 2).InSessionMenu().Build().ToBytes());
        (await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator)).State.ShouldBe(ConnectionState.SessionSuspended);

        view.SetFrame(OwnCar(500, 3).WithDrivers(field).BuildBytes());
        view.RewriteAfterNextRead(OwnCar(500).InRaceSession("Another track", "Layout").WithDrivers(field).BuildBytes());

        (await NextAsync<ConnectionStateChanged>(enumerator)).State.ShouldBe(ConnectionState.InSession);
        (await NextSkippingSamplesAsync<LapCompleted>(enumerator)).Lap.LapNumber.ShouldBe(3);
        await NextAsync<SessionEnded>(enumerator);
    }

    /// <summary>
    /// A recording that began then would be stored as the other driver's, all of it. The first two are what the game says
    /// today, where the missing id is enough to stop it. The others each have one sign alone, in a frame that is fine otherwise.
    /// </summary>
    [Theory]
    [InlineData("a player")]
    [InlineData("a computer driver")]
    [InlineData("a car that somebody else controls")]
    [InlineData("a car with the id of somebody else")]
    [InlineData("a replay")]
    [InlineData("a car that a replay controls")]
    public async Task No_session_starts_before_the_player_drives(string watched)
    {
        byte[] Watched(int ticks) => (watched switch
        {
            "a player" => OwnCar(0).Watching(3, "Somebody", 99, 5),
            "a computer driver" => OwnCar(0).Watching(3, "Somebody", null, 5),
            "a car that somebody else controls" => OwnCar(ticks).Configure((ref R3ESharedRaw raw) => raw.ControlType = (int)R3EControlType.Remote),
            "a car with the id of somebody else" => OwnCar(ticks).Configure((ref R3ESharedRaw raw) => raw.VehicleInfo.UserId = 99),
            "a replay" => OwnCar(ticks).InReplay(),
            _ => OwnCar(ticks).Configure((ref R3ESharedRaw raw) => raw.ControlType = (int)R3EControlType.Replay),
        }).Build().ToBytes();

        var view = new FakeSharedMemoryView(Watched(1));
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        var next = enumerator.MoveNextAsync().AsTask();
        var ticks = 1;
        await view.WaitForPollsAsync(10, cts.Token, () => view.SetFrame(Watched(++ticks)));
        next.IsCompleted.ShouldBeFalse("no session may start while somebody else is watched.");

        view.SetFrame(OwnCar(1000).Build().ToBytes());
        (await next).ShouldBeTrue();
        var session = (await NextAsync<SessionStarted>(enumerator)).Session;
        session.SimDriverId.ShouldBe("4242");
        session.PlayerName.ShouldBe("Me");
        session.SimCarId.ShouldBe("11");
    }

    /// <summary>The last lap would be lost if the game took over the car at the flag, and the id is not always there.</summary>
    [Theory]
    [InlineData((int)R3EControlType.Ai, Me, Me)]
    [InlineData((int)R3EControlType.Player, Me, -1)]
    [InlineData((int)R3EControlType.Player, -1, Me)]
    public async Task The_own_car_is_recorded_whoever_drives_it_and_wherever_its_id_is(int controlType, int ofThePlayer, int ofTheCar)
    {
        byte[] Frame(int ticks, int laps) => OwnCar(ticks, laps)
            .Configure((ref R3ESharedRaw raw) => (raw.ControlType, raw.Player.UserId, raw.VehicleInfo.UserId) = (controlType, ofThePlayer, ofTheCar)).Build().ToBytes();

        var view = new FakeSharedMemoryView(OwnCar(100).Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        view.SetFrame(OwnCar(110).Build().ToBytes());
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);

        view.SetFrame(Frame(200, 1));

        (await NextSkippingSamplesAsync<LapCompleted>(enumerator)).Lap.LapNumber.ShouldBe(1);
    }

    /// <summary>Somebody is in the garage menu before they watch another car, so the session is suspended already.</summary>
    [Fact]
    public async Task The_log_says_what_the_session_waits_for_also_when_that_changes()
    {
        var clock = new FakeTimeProvider();
        var view = new FakeSharedMemoryView(OwnCar(100).Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view, clock: clock);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        async Task<ConnectionStateChanged> ChangeAsync(byte[] frame, TimeSpan passes = default)
        {
            clock.Advance(passes);
            view.SetFrame(frame);
            while (true)
            {
                var next = enumerator.MoveNextAsync().AsTask();
                while (!next.IsCompleted)
                {
                    clock.Advance(FastOptions.PollInterval);
                    await Task.Delay(1, cts.Token);
                }

                (await next).ShouldBeTrue();
                if (enumerator.Current.Value is ConnectionStateChanged changed)
                {
                    return changed;
                }
            }
        }

        await ChangeAsync(OwnCar(100).Build().ToBytes()); // -> Connected
        await ChangeAsync(OwnCar(110).Build().ToBytes()); // -> InSession
        var menu = OwnCar(120).InSessionMenu().Build().ToBytes();
        (await ChangeAsync(menu)).Reason.ShouldNotBeNull().ShouldContain("menu");
        var watching = await ChangeAsync(OwnCar(0).Watching(3, "Somebody", 99, 5).InSessionMenu().Build().ToBytes(), TimeSpan.FromMinutes(2));
        watching.State.ShouldBe(ConnectionState.SessionSuspended);
        watching.Reason.ShouldNotBeNull().ShouldContain("another car");
        watching.Reason.ShouldNotContain("Somebody");
        (await ChangeAsync(menu, TimeSpan.FromMinutes(2))).Reason.ShouldNotBeNull().ShouldContain("menu");
        (await ChangeAsync(OwnCar(120).InReplay().Build().ToBytes())).Reason.ShouldNotBeNull().ShouldContain("replay");

        // The main menu, where the game says -1 to nearly everything and has no player.
        var mainMenu = new R3ESharedRawBuilder().InMenus().Configure((ref R3ESharedRaw raw) =>
        {
            raw.Player = default;
            (raw.GameInMenus, raw.GamePaused, raw.GameInReplay, raw.ControlType) = (-1, -1, -1, -1);
        }).Build().ToBytes();
        (await ChangeAsync(mainMenu)).Reason.ShouldNotBeNull().ShouldContain("menu");
        (await ChangeAsync(OwnCar(120).InReplay().Build().ToBytes())).Reason.ShouldNotBeNull().ShouldContain("replay");

        (await ChangeAsync(menu)).Reason.ShouldNotBeNull().ShouldContain("menu");
        var byItsControl = OwnCar(120).Configure((ref R3ESharedRaw raw) => raw.ControlType = (int)R3EControlType.Replay).Build().ToBytes();
        (await ChangeAsync(byItsControl)).Reason.ShouldNotBeNull().ShouldContain("replay");

        // Five minutes in all, and none of the changes above has started them again.
        clock.Advance(TimeSpan.FromSeconds(70));
        var ended = await ChangeAsync(OwnCar(120).InReplay().Build().ToBytes());
        ended.State.ShouldBe(ConnectionState.Connected);
        ended.Reason.ShouldNotBeNull().ShouldContain("abandoned");
    }

    [Fact]
    public async Task NoSamplesArePublishedWhileSuspended()
    {
        // A paused simulator republishes the same frame forever. Sampling it at the poll rate would
        // store thousands of identical rows describing a stationary car and, worse, make a pause
        // look like a stint of perfectly consistent laps to anything reading the telemetry back.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(100)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        // game_paused rather than a menu: the other way a frame stops describing a moving car.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .Paused()
            .WithTicks(100)
            .Build()
            .ToBytes());

        var suspended = await NextAsync<ConnectionStateChanged>(enumerator);
        suspended.State.ShouldBe(ConnectionState.SessionSuspended);

        // The very next event must be the resume, however often the frozen frame is polled before.
        var following = enumerator.MoveNextAsync().AsTask();
        await view.WaitForPollsAsync(10, cts.Token);
        following.IsCompleted.ShouldBeFalse("nothing may be emitted while the session is suspended.");

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(220)
            .Build()
            .ToBytes());

        (await following).ShouldBeTrue();
        enumerator.Current.Value.ShouldBeOfType<ConnectionStateChanged>().State.ShouldBe(
            ConnectionState.InSession,
            "no TelemetrySampleReceived may be emitted between suspending and resuming.");
    }

    [Fact]
    public async Task RestartFromTheInSessionMenu_EndsTheSessionRatherThanResuming()
    {
        // Restarting from the ESC menu returns to the same track, layout, type and iteration -- the
        // session key is identical, so only the re-based tick counter distinguishes it from an
        // ordinary resume. Getting this wrong would silently append a second run's telemetry to the
        // first run's session.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(900)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var started = await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .InSessionMenu()
            .WithTicks(900)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> SessionSuspended

        // Resume, but with the tick counter re-based -- the driver chose "restart session".
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(5)
            .Build()
            .ToBytes());

        var ended = await NextAsync<SessionEnded>(enumerator);
        ended.RecordingId.ShouldBe(started.Session.RecordingId);

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        // A session only starts while the clock runs.
        view.SetFrame(new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(10).Build().ToBytes());
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession

        var restarted = await NextAsync<SessionStarted>(enumerator);
        restarted.Session.RecordingId.ShouldNotBe(started.Session.RecordingId);
    }

    [Fact]
    public async Task SessionIterationChange_EndsTheSessionEvenThoughEverythingElseMatches()
    {
        // Two qualifying sessions at the same track differ in nothing but session_iteration. Before
        // it joined the key, the only thing separating them was the trip through the menus in
        // between -- which is exactly the coupling that made a pause look like a new session.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithSessionType(R3ESessionType.Qualify)
            .WithSessionIteration(1)
            .WithTicks(100)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var first = await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        // Same track, same layout, same type, higher tick count -- only the iteration moves on.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithSessionType(R3ESessionType.Qualify)
            .WithSessionIteration(2)
            .WithTicks(200)
            .Build()
            .ToBytes());

        var ended = await NextAsync<SessionEnded>(enumerator);
        ended.RecordingId.ShouldBe(first.Session.RecordingId);

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession

        var second = await NextAsync<SessionStarted>(enumerator);
        second.Session.RecordingId.ShouldNotBe(first.Session.RecordingId);
    }

    [Fact]
    public async Task ASessionKeyThatFlickersForLessThanTheDebounce_NeverStartsASession()
    {
        // The game publishes the next session's type while it is still loading, which produced real
        // database rows lasting a fraction of a second and holding a handful of samples.
        var options = FastOptions with { SessionStartDebounce = TimeSpan.FromMilliseconds(200) };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);

        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(options, () => view, clock: clock);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        // A brief glimpse of a session that is still loading...
        var next = enumerator.MoveNextAsync().AsTask();
        Task PollForAsync(int milliseconds) =>
            view.WaitForPollsAsync(milliseconds / 2, cts.Token, () => clock.Advance(options.PollInterval));

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Flicker Track", "Flicker Layout")
            .WithTicks(10)
            .Build()
            .ToBytes());

        await PollForAsync(100);

        // ...gone again before the debounce elapses.
        view.SetFrame(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await PollForAsync(150);
        next.IsCompleted.ShouldBeFalse("a glimpse is no session.");

        // The session that actually loads is the one that must be recorded.
        void Drive(int ticks) => view.SetFrame(
            new R3ESharedRawBuilder().InRaceSession("Real Track", "Real Layout").WithTicks(ticks).Build().ToBytes());

        Drive(500);
        await PollForAsync(190);
        next.IsCompleted.ShouldBeFalse("the session has not been there for long enough yet.");

        // Long enough, but this can be the last frame of a game that has exited.
        await PollForAsync(400);
        next.IsCompleted.ShouldBeFalse("nothing moves.");

        for (var ticks = 501; !next.IsCompleted; ticks++)
        {
            Drive(ticks);
            clock.Advance(options.PollInterval);
            await Task.Delay(1, cts.Token);
        }

        (await next).ShouldBeTrue();
        enumerator.Current.Value.ShouldBeOfType<ConnectionStateChanged>().State.ShouldBe(ConnectionState.InSession);

        var started = await NextAsync<SessionStarted>(enumerator);
        started.Session.TrackName.ShouldBe(
            "Real Track",
            "the half-loaded session must never have been started -- only the one whose key settled.");
    }

    [Fact]
    public async Task The_time_without_the_game_does_not_count_for_a_session_that_is_loading()
    {
        var options = FastOptions with { SessionStartDebounce = TimeSpan.FromMilliseconds(200) };
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(options, () => view, clock: clock);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();
        int ticks = 0;
        void Drive(int major) => view.SetFrame(
            new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(++ticks).WithVersion(major, 5).Build().ToBytes());

        async Task<ConnectionState> NextStateAsync(int major, int framesOfThree = 0)
        {
            var next = NextAsync<ConnectionStateChanged>(enumerator);
            for (int frame = 0; !next.IsCompleted; frame++)
            {
                Drive(frame < framesOfThree ? 3 : major);
                clock.Advance(options.ReconnectDelay);
                await Task.Delay(1, cts.Token);
            }

            return (await next).State;
        }

        (await NextStateAsync(3)).ShouldBe(ConnectionState.Connected);
        (await NextStateAsync(4, framesOfThree: 10)).ShouldBe(ConnectionState.Disconnected);
        (await NextStateAsync(4)).ShouldBe(ConnectionState.WaitingForSimulator);

        clock.Advance(TimeSpan.FromMinutes(2));
        (await NextStateAsync(3)).ShouldBe(ConnectionState.Connected);
        var back = clock.GetUtcNow();
        (await NextStateAsync(3)).ShouldBe(ConnectionState.InSession);
        (clock.GetUtcNow() - back).ShouldBeGreaterThanOrEqualTo(options.SessionStartDebounce);
    }

    [Fact]
    public async Task ASuspensionOutlastingMaxSuspendDuration_EndsTheSession()
    {
        // Suspension keeps a session open across a pause, so it needs its own upper bound: quitting
        // to the main menu and walking away must not leave a session open indefinitely. This is
        // also the only liveness check that can run while suspended, since a paused game freezes
        // the tick counter that StaleFrameTimeout watches.
        var options = FastOptions with { MaxSuspendDuration = TimeSpan.FromMilliseconds(150) };

        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(options, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(100)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var started = await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        view.SetFrame(new R3ESharedRawBuilder().InMenus().Build().ToBytes());

        var suspended = await NextAsync<ConnectionStateChanged>(enumerator);
        suspended.State.ShouldBe(ConnectionState.SessionSuspended);

        var ended = await NextAsync<SessionEnded>(enumerator);
        ended.RecordingId.ShouldBe(started.Session.RecordingId);

        var connected = await NextAsync<ConnectionStateChanged>(enumerator);
        connected.State.ShouldBe(ConnectionState.Connected);
        connected.Reason.ShouldNotBeNull().ShouldContain("suspended");
    }

    [Fact]
    public async Task InSessionRestart_SameKeyButTicksRegress_EndsThenStartsNewSessionWithResetSequence()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track A", "Layout A")
            .WithTicks(500)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var firstSession = await NextAsync<SessionStarted>(enumerator);
        Guid firstRecordingId = firstSession.Session.RecordingId;

        var firstSample = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        firstSample.Sample.SequenceNumber.ShouldBe(0L);

        // Advance one more tick so the sequence number is off zero before the restart.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track A", "Layout A")
            .WithTicks(600)
            .Build()
            .ToBytes());

        var secondSample = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        secondSample.Sample.SequenceNumber.ShouldBe(1L);

        // Same (track, layout, session type) tuple, but game_simulation_ticks regresses -- this is
        // what an in-game "restart session" looks like, since everything else stays identical.
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track A", "Layout A")
            .WithTicks(5)
            .Build()
            .ToBytes());

        var sessionEnded = await NextAsync<SessionEnded>(enumerator);
        sessionEnded.RecordingId.ShouldBe(firstRecordingId);

        var toConnected = await NextAsync<ConnectionStateChanged>(enumerator);
        toConnected.State.ShouldBe(ConnectionState.Connected);

        var toInSessionAgain = await NextAsync<ConnectionStateChanged>(enumerator);
        toInSessionAgain.State.ShouldBe(ConnectionState.InSession);

        var newSession = await NextAsync<SessionStarted>(enumerator);
        newSession.Session.RecordingId.ShouldNotBe(firstRecordingId, "a restarted session must be assigned a brand new RecordingId.");

        var newSample = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        newSample.Sample.RecordingId.ShouldBe(newSession.Session.RecordingId);
        newSample.Sample.SequenceNumber.ShouldBe(0L, "sequence numbers must reset to the same base for the new session.");
    }

    [Fact]
    public async Task ViewBecomesInvalidMidSession_EmitsSessionEndedThenDisconnected()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(10)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var session = await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator); // first sample

        // Simulate the game process disappearing mid-session.
        view.Invalidate();

        var sessionEnded = await NextAsync<SessionEnded>(enumerator);
        sessionEnded.RecordingId.ShouldBe(session.Session.RecordingId);

        var disconnected = await NextAsync<ConnectionStateChanged>(enumerator);
        disconnected.State.ShouldBe(ConnectionState.Disconnected);
        disconnected.Reason.ShouldNotBeNull();
    }

    [Fact]
    public async Task ACompletedLapsJumpAcrossASkippedPoll_EmitsOneLapCompletedPerLap()
    {
        // A missed poll (GC pause, stalled frame, descheduled process) advances completed_laps by
        // more than one. Emitting a single LapCompleted and absorbing the whole delta silently
        // deletes the laps in between -- and because raw data is permanent, they never come back.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(100)
            .WithCompletedLaps(0)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        // Three laps completed between two observations, with only the newest one's timings
        // available in the snapshot (lap_time_previous_self always describes the most recent lap).
        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(200)
            .WithCompletedLaps(3)
            .Configure((ref R3ESharedRaw raw) =>
            {
                raw.LapTimePreviousSelf = 91.5f;
                raw.PrevLapValid = 1;
            })
            .Build()
            .ToBytes());

        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        var first = await NextAsync<LapCompleted>(enumerator);
        var second = await NextAsync<LapCompleted>(enumerator);
        var third = await NextAsync<LapCompleted>(enumerator);

        first.Lap.LapNumber.ShouldBe(1);
        second.Lap.LapNumber.ShouldBe(2);
        third.Lap.LapNumber.ShouldBe(3);

        // Only the newest lap may claim the snapshot's timings; copying them onto the skipped laps
        // would invent three identical 91.5 s laps that were never driven.
        first.Lap.LapTime.ShouldBeNull();
        second.Lap.LapTime.ShouldBeNull();
        third.Lap.LapTime.ShouldBe(TimeSpan.FromSeconds(91.5));
        third.Lap.IsValid.ShouldBeTrue();
    }

    [Fact]
    public async Task TornFrame_IsDiscardedRatherThanPublishedAsASample()
    {
        // RaceRoom overwrites the shared memory block in place with no sequence lock, so a read can
        // straddle two frames and yield a snapshot that never existed. Such a sample would be
        // stored permanently, so the tick counter is re-read after the copy and a mismatch discards
        // the tick.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        byte[] staleFrame = new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(100)
            .WithSpeed(10f)
            .Build()
            .ToBytes();

        byte[] freshFrame = new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(200)
            .WithSpeed(99f)
            .Build()
            .ToBytes();

        view.SetFrame(staleFrame);

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);
        (await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator)).Sample.Sample.Speed.ShouldBe(10f);

        // The next poll copies the stale frame, but the "game" swaps in the fresh one before the
        // consistency re-read lands -- the classic torn read.
        view.RewriteAfterNextRead(freshFrame);

        var next = await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        next.Sample.Sample.Speed.ShouldBe(
            99f,
            "the torn snapshot must be discarded; the next sample published must come from a whole frame.");
    }

    [Fact]
    public async Task FrozenTickCounterMidSession_EndsTheSessionAndReconnects()
    {
        // Regression test for the "game exited but the mapping outlives it" bug: RaceRoom's shared
        // memory section stays readable while this process holds a handle to it, so an exited game
        // looks like a live one whose last frame never changes. Nothing else in the state machine
        // catches that -- the frame is on-track, the session key is identical, and the tick counter
        // is equal rather than lower, so the tick-*regression* check never fires either. Without a
        // stale-frame timeout the source stays InSession forever, re-uploading a dead frame at
        // 60 Hz and never attempting a reconnect.
        var options = FastOptions with { StaleFrameTimeout = TimeSpan.FromMilliseconds(150) };

        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        int viewsOpened = 0;
        await using var source = new RaceRoomTelemetrySource(options, () =>
        {
            viewsOpened++;
            return view;
        });

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        viewsOpened.ShouldBe(1);

        view.SetFrame(new R3ESharedRawBuilder()
            .InRaceSession("Track", "Layout")
            .WithTicks(1234)
            .Build()
            .ToBytes());

        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        var session = await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator); // first sample

        // The "game" now exits: the frame is never updated again, so game_simulation_ticks stays
        // pinned at 1234 while the view happily keeps serving it.
        var sessionEnded = await NextSkippingSamplesAsync<SessionEnded>(enumerator);
        sessionEnded.RecordingId.ShouldBe(session.Session.RecordingId);

        var disconnected = await NextAsync<ConnectionStateChanged>(enumerator);
        disconnected.State.ShouldBe(ConnectionState.Disconnected);
        disconnected.Reason.ShouldNotBeNull().ShouldContain("tick counter");

        // ...and the source must go back around the reconnect loop rather than sitting dead.
        var reconnected = await NextAsync<ConnectionStateChanged>(enumerator);
        reconnected.State.ShouldBe(ConnectionState.Connected);
        viewsOpened.ShouldBe(2, "a stale-frame disconnect must be followed by a genuine reconnect attempt.");

        // The frame that the game left behind is still there, and still looks like somebody driving.
        var next = enumerator.MoveNextAsync().AsTask();
        await view.WaitForPollsAsync(10, cts.Token);
        next.IsCompleted.ShouldBeFalse("no session may start from the frame that ended the last one.");

        view.SetFrame(new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(20).Build().ToBytes());
        (await next).ShouldBeTrue();
        enumerator.Current.Value.ShouldBeOfType<ConnectionStateChanged>().State.ShouldBe(ConnectionState.InSession);
    }

    [Fact]
    public async Task A_new_reason_for_waiting_is_reported()
    {
        // The collector is started before the game, so "not running" always comes first. A game that it then
        // refuses would otherwise look like one that isn't running.
        FakeSharedMemoryView? view = null;
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view ?? throw new FileNotFoundException());

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        (await NextAsync<ConnectionStateChanged>(enumerator)).Reason.ShouldNotBeNull().ShouldContain("not currently running");

        view = new FakeSharedMemoryView(new R3ESharedRawBuilder().WithVersion(4, 0).Build().ToBytes());

        var refused = await NextAsync<ConnectionStateChanged>(enumerator);
        refused.State.ShouldBe(ConnectionState.WaitingForSimulator);
        refused.Reason.ShouldNotBeNull().ShouldContain("4");
    }

    [Theory]
    [InlineData(4, 0, 0)]
    [InlineData(3, 5, 8)] // The same version, with something more about each driver.
    public async Task Another_version_of_the_game_ends_the_session_that_the_last_one_left_behind(int major, int minor, int moreAboutDrivers)
    {
        // Quitting the game from a menu can't be seen, and the block stays open. The game that writes to it next can
        // be another version, and can be in what looks like the same session.
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected
        view.SetFrame(new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(100).Build().ToBytes());
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);
        view.SetFrame(new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(100).InMenus().Build().ToBytes());
        (await NextSkippingSamplesAsync<ConnectionStateChanged>(enumerator)).State.ShouldBe(ConnectionState.SessionSuspended);

        view.SetFrame(new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(200).WithVersion(major, minor)
            .WithLayoutSelfDescription(R3EVersionGate.ExpectedAllDriversOffset, R3EVersionGate.ExpectedDriverDataSize + moreAboutDrivers).Build().ToBytes());

        await NextAsync<SessionEnded>(enumerator);
        (await NextAsync<ConnectionStateChanged>(enumerator)).State.ShouldBe(ConnectionState.Disconnected);
        (await NextAsync<ConnectionStateChanged>(enumerator)).State.ShouldBe(ConnectionState.WaitingForSimulator);
    }

    [Fact]
    public async Task A_lap_count_that_comes_late_is_no_completed_lap()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        await using var source = new RaceRoomTelemetrySource(FastOptions, () => view);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        await NextAsync<ConnectionStateChanged>(enumerator); // -> Connected

        byte[] Frame(int ticks, int laps) =>
            new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(ticks).WithCompletedLaps(laps).Build().ToBytes();

        view.SetFrame(Frame(100, -1));
        await NextAsync<ConnectionStateChanged>(enumerator); // -> InSession
        await NextAsync<SessionStarted>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        view.SetFrame(Frame(110, 5));
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);
        await NextAsync<TelemetrySampleReceived<RaceRoomReading>>(enumerator);

        view.SetFrame(Frame(120, 6));
        (await NextSkippingSamplesAsync<LapCompleted>(enumerator)).Lap.LapNumber.ShouldBe(6);
    }

    /// <summary>
    /// An unrecognised failure to open the block must not end the run. Faulted is reached from
    /// TryConnect's catch-all, which means "we do not know what this was" rather than "this cannot
    /// get better", and the errors that land there in practice — a transient permissions or mapping
    /// error while the game is starting — clear on their own. When Faulted was terminal the loop
    /// spun at the full poll rate producing nothing, so a fault a retry would have cleared instead
    /// cost the whole session and needed the collector restarted by hand.
    /// </summary>
    [Fact]
    public async Task UnexpectedOpenFailure_FaultsButKeepsRetrying()
    {
        var view = new FakeSharedMemoryView(new R3ESharedRawBuilder().InMenus().Build().ToBytes());
        int viewsOpened = 0;

        // Fails once with an exception TryConnect does not recognise, then behaves.
        await using var source = new RaceRoomTelemetrySource(FastOptions, () =>
        {
            viewsOpened++;
            return viewsOpened == 1
                ? throw new InvalidOperationException("something nobody anticipated")
                : view;
        });

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        await using var enumerator = source.ReadAllAsync(cts.Token).GetAsyncEnumerator();

        var faulted = await NextAsync<ConnectionStateChanged>(enumerator);
        faulted.State.ShouldBe(ConnectionState.Faulted);
        faulted.Reason.ShouldNotBeNull().ShouldContain("something nobody anticipated");

        // The point of the test: the next tick retries instead of sitting dead forever.
        var connected = await NextAsync<ConnectionStateChanged>(enumerator);
        connected.State.ShouldBe(ConnectionState.Connected);
        viewsOpened.ShouldBe(2, "a faulted source must attempt to reopen the shared memory block.");
    }
}
