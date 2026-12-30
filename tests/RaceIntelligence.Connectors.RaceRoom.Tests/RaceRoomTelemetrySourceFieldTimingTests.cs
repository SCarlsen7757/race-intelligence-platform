using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>
/// The timing of the field while the player doesn't drive: it goes on while they sit in the garage or watch another car, and
/// nothing else does.
/// </summary>
public sealed class RaceRoomTelemetrySourceFieldTimingTests : IAsyncLifetime
{
    private static readonly RaceRoomConnectorOptions Options = new()
    {
        PollInterval = TimeSpan.FromMilliseconds(2),
        ReconnectDelay = TimeSpan.FromMilliseconds(5),
        StaleFrameTimeout = TimeSpan.FromMinutes(5),
        MaxSuspendDuration = TimeSpan.FromMinutes(5),
        SessionStartDebounce = TimeSpan.Zero,
        DriverIdWait = TimeSpan.Zero,
        StandingsInterval = TimeSpan.Zero,
    };

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeSharedMemoryView _view = new(new R3ESharedRawBuilder().InMenus().BuildBytes());
    private readonly ConcurrentQueue<object> _events = [];
    private CancellationTokenSource _stop = null!;
    private RaceRoomTelemetrySource _source = null!;
    private Task _reading = Task.CompletedTask;

    public ValueTask InitializeAsync()
    {
        Begin(Options);
        return ValueTask.CompletedTask;
    }

    private void Begin(RaceRoomConnectorOptions options)
    {
        _stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _stop.CancelAfter(TimeSpan.FromSeconds(30));
        _source = new RaceRoomTelemetrySource(options, () => _view, clock: _clock);
        _reading = Task.Run(async () =>
        {
            await foreach (var one in _source.ReadAllAsync(_stop.Token))
            {
                _events.Enqueue(one.Value);
            }
        });
    }

    public ValueTask DisposeAsync() => DisposeSourceAsync();

    private async ValueTask DisposeSourceAsync()
    {
        await _stop.CancelAsync();
        await _reading.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await _source.DisposeAsync();
        _stop.Dispose();
    }

    /// <summary>Shows the source a frame for a few polls. What it said to that.</summary>
    private async Task<object[]> ShowAsync(R3ESharedRawBuilder frame, TimeSpan passes = default)
    {
        _events.Clear();
        _view.SetFrame(frame.BuildBytes());
        _clock.Advance(passes);
        var polls = _view.WaitForPollsAsync(12, _stop.Token);
        while (!polls.IsCompleted)
        {
            _clock.Advance(Options.PollInterval);
            await Task.Delay(1, _stop.Token);
        }

        await polls;
        return [.. _events];
    }

    private static SessionStandings[] Standings(object[] events) => [.. events.OfType<StandingsUpdated>().Select(one => one.Standings)];

    private static R3EDriverData Car(string name, int slot, int user, int laps, float place) =>
        new R3EDriverDataBuilder().WithName(name).WithSlotId(slot).WithUserId(user).WithPlace(slot, slot).WithLapProgress(laps, place, 1).Build();

    /// <summary>The player, somebody else and a computer driver. The others are at this place on their lap.</summary>
    private static R3EDriverData[] Field(float place, int laps = 3) =>
        [Car("Kimi", 1, 4242, laps, 0.02f), Car("Rival", 2, 99, laps, place), Car("Bot", 3, -1, laps, place)];

    /// <summary>The clock follows the others, so that a frame with another place is a later one.</summary>
    private static R3ESharedRawBuilder OwnCar(int ticks, float place, int laps = 3) => new R3ESharedRawBuilder()
        .InRaceSession("Track", "Layout").WithTicks(ticks).WithSimulationTime(ticks / 400.0).WithCompletedLaps(laps).WithPlayerName("Kimi")
        .Configure((ref R3ESharedRaw raw) => (raw.VehicleInfo.UserId, raw.VehicleInfo.SlotId, raw.SessionTimeRemaining) = (4242, 1, 600))
        .WithDrivers(Field(place, laps));

    private static R3ESharedRawBuilder WatchingRival(float place) => OwnCar(0, place).Watching(2, "Rival", 99, 3).InSessionMenu();

    private static R3ESharedRawBuilder WatchingBot(float place) => OwnCar(0, place).Watching(3, "Bot", null, 3).InSessionMenu();

    /// <summary>The recording that began.</summary>
    private async Task<Guid> DriveAsync(int laps = 3)
    {
        object[] events = [.. await ShowAsync(OwnCar(1000, 0.1f, laps)), .. await ShowAsync(OwnCar(1010, 0.11f, laps))];
        return events.OfType<SessionStarted>().ShouldHaveSingleItem().Session.RecordingId;
    }

    [Theory]
    [InlineData("in the garage")]
    [InlineData("watching a player")]
    [InlineData("watching a computer driver")]
    public async Task It_goes_on(string while_)
    {
        var recording = await DriveAsync();
        R3ESharedRawBuilder Frame(float place) => while_ switch
        {
            "in the garage" => OwnCar((int)(place * 10_000), place).InSessionMenu(),
            "watching a player" => WatchingRival(place),
            _ => WatchingBot(place),
        };
        // What the block says of a pit stop is about the car it shows.
        await ShowAsync(Frame(0.2f).Configure((ref R3ESharedRaw raw) => raw.PitState = 1));

        var events = await ShowAsync(Frame(0.3f).Configure((ref R3ESharedRaw raw) => raw.PitState = 1));

        var standings = Standings(events).ShouldHaveSingleItem("only what is new is sent.");
        events.Length.ShouldBe(1, "no samples, laps or changes of state.");
        standings.RecordingId.ShouldBe(recording);
        standings.Drivers.Select(driver => driver.DisplayName).ShouldBe(["Kimi", "Rival", "Bot"]);
        standings.Drivers.Select(driver => driver.TrackPositionFraction).ShouldBe([0.02f, 0.3f, 0.3f]);
        standings.Drivers.Where(driver => driver.SimDriverId == "4242").ShouldHaveSingleItem().DisplayName.ShouldBe("Kimi");
        standings.Drivers[2].IsComputer.ShouldBeTrue();

        var isOwn = while_ == "in the garage";
        // The last time of the own car was 2.525.
        standings.SimulationTime!.Value.ShouldBeInRange(isOwn ? 7.5 : 2.525, isOwn ? 7.5 : 4);
        (standings.Drivers[0].PitLaneState == PitLaneState.Requested).ShouldBe(isOwn);
        standings.Drivers[2].PitLaneState.ShouldNotBe(PitLaneState.Requested);

        // Back on the track it is the same recording, and all of it goes on.
        events = [.. await ShowAsync(OwnCar(5000, 0.4f)), .. await ShowAsync(OwnCar(5010, 0.41f))];
        events.OfType<SessionStarted>().ShouldBeEmpty();
        events.OfType<SessionEnded>().ShouldBeEmpty();
        events.OfType<TelemetrySampleReceived<RaceRoomReading>>().ShouldNotBeEmpty();
        Standings(events)[^1].SimulationTime.ShouldBe(5010 / 400.0);
        Standings(events).ShouldAllBe(one => one.RecordingId == recording);
    }

    /// <summary>
    /// Read just as the player goes to watch, a block can still have their id and clock, with the slot, the name and the speed
    /// of the other. In the timing that one would become the player, for good.
    /// </summary>
    [Fact]
    public async Task Half_a_frame_does_not_make_a_watched_computer_driver_the_player()
    {
        await DriveAsync();
        var player = OwnCar(1100, 0.2f).Build().Player;

        var events = await ShowAsync(OwnCar(1100, 0.2f).Watching(3, "Bot", null, 7).Configure((ref R3ESharedRaw raw) => raw.Player = player));

        Standings(events).ShouldAllBe(one => one.Drivers[1].TrackPositionFraction != 0.2f);
        events.OfType<LapCompleted>().ShouldBeEmpty();
        events.OfType<TelemetrySampleReceived<RaceRoomReading>>().ShouldAllBe(one => one.Sample.Sample.Speed < 59);

        Standings(await ShowAsync(WatchingBot(0.3f))).ShouldHaveSingleItem()
            .Drivers.Select(driver => driver.SimDriverId == "4242").ShouldBe([true, false, false]);

        // The same on the way back, where the clock can come after the id.
        R3ESharedRawBuilder Half(int ticks, int slot = 3) => OwnCar(ticks, 0.4f).Watching(slot, "Bot", null, 7)
            .Configure((ref R3ESharedRaw raw) => raw.Player = OwnCar(ticks, 0.4f).Build().Player);
        (await ShowAsync(Half(ticks: 0))).ShouldBeEmpty();
        (await ShowAsync(Half(ticks: 1500))).ShouldBeEmpty();
        (await ShowAsync(Half(ticks: 1510, slot: 4))).ShouldBeEmpty("it is another car than a moment ago.");
    }

    /// <summary>A clock of 0 is not the time of the game, and one that comes back from it would be a jump of the whole session.</summary>
    [Fact]
    public async Task A_clock_that_is_gone_before_the_id_is_neither_a_restart_nor_a_time()
    {
        await DriveAsync();

        object[] events = [.. await ShowAsync(OwnCar(0, 0.2f)), .. await ShowAsync(OwnCar(1200, 0.3f))];

        events.OfType<SessionEnded>().ShouldBeEmpty();
        Standings(events).ShouldAllBe(standings => standings.SimulationTime > 0);
        Standings(events)[^1].Drivers[1].TrackPositionFraction.ShouldBe(0.3f);
    }

    /// <summary>The first frame after another car is not trusted yet, and it can be of the new race already.</summary>
    [Fact]
    public async Task Nothing_is_sent_of_the_first_frame_after_a_restart_while_watching()
    {
        var recording = await DriveAsync(laps: 0);
        await ShowAsync(OwnCar(8000, 0.2f, laps: 0).InSessionMenu());
        await ShowAsync(WatchingRival(0.3f).WithDrivers(Field(0.3f, laps: 0)));

        (await ShowAsync(OwnCar(2000, 0.01f, laps: 0))).ShouldBeEmpty();

        (await ShowAsync(OwnCar(2010, 0.02f, laps: 0))).OfType<SessionEnded>().ShouldHaveSingleItem().RecordingId.ShouldBe(recording);
    }

    /// <summary>The player has done no lap, so only the others show it, and only in the first frame after the pause.</summary>
    [Fact]
    public async Task A_restart_in_a_pause_shows_by_the_laps_of_the_others()
    {
        var recording = await DriveAsync(laps: 0);
        R3EDriverData[] Others(int laps) => [Car("Kimi", 1, 4242, 0, 0.02f), Car("Rival", 2, 99, laps, 0.3f), Car("Bot", 3, -1, laps, 0.3f)];
        await ShowAsync(OwnCar(1100, 0.3f, laps: 0).WithDrivers(Others(laps: 4)));
        await ShowAsync(OwnCar(1100, 0.3f, laps: 0).WithDrivers(Others(laps: 4)).InSessionMenu().Paused());

        var events = await ShowAsync(OwnCar(9000, 0.3f, laps: 0).WithDrivers(Others(laps: 0)));

        events.OfType<SessionEnded>().ShouldHaveSingleItem().RecordingId.ShouldBe(recording);
        events.OfType<TelemetrySampleReceived<RaceRoomReading>>().ShouldAllBe(one => one.Sample.RecordingId != recording);
        Standings(events).ShouldAllBe(standings => standings.RecordingId != recording);
    }

    /// <summary>
    /// A restart can reach the cars one at a time, here with the player back in between. The new race may not go on in the old
    /// recording.
    /// </summary>
    [Fact]
    public async Task A_restart_that_is_half_done_when_the_player_is_back_ends_the_recording()
    {
        var recording = await DriveAsync(laps: 0);
        R3ESharedRawBuilder Frame(int ticks, int rival, int bot) => OwnCar(ticks, 0.3f, laps: 0)
            .WithDrivers([Car("Kimi", 1, 4242, 0, 0.02f), Car("Rival", 2, 99, rival, 0.3f), Car("Bot", 3, -1, bot, 0.3f)]);
        await ShowAsync(Frame(1100, rival: 4, bot: 2));
        await ShowAsync(Frame(1100, rival: 4, bot: 2).InSessionMenu().Paused());

        Standings(await ShowAsync(Frame(9000, rival: 0, bot: 2))).ShouldBeEmpty();
        var events = await ShowAsync(Frame(9010, rival: 0, bot: 0));

        events.OfType<SessionEnded>().ShouldHaveSingleItem().RecordingId.ShouldBe(recording);
        Standings(events).ShouldAllBe(standings => standings.RecordingId != recording);
    }

    /// <summary>
    /// The game gives no time then. The race doesn't go on in a pause or while the game hangs. The live page takes a time that
    /// stands still while cars move for a clock that is broken, so it may not do that either.
    /// </summary>
    [Fact]
    public async Task The_time_goes_on_while_another_car_is_watched_but_not_when_the_game_stands_still()
    {
        var place = 0.2f;
        var times = new List<double>();
        async Task WatchAsync(double seconds, bool isPaused = false, bool hangs = false)
        {
            _events.Clear();
            await _view.WaitForPollsAsync((int)(seconds / 0.25), _stop.Token, beforeEach: () =>
            {
                place += isPaused || hangs ? 0 : 0.001f;
                _view.SetFrame((isPaused ? WatchingRival(place).Paused() : WatchingRival(place)).BuildBytes());
                _clock.Advance(TimeSpan.FromSeconds(0.25));
            });
            times.AddRange(Standings([.. _events]).Select(standings => standings.SimulationTime!.Value));
        }
        await DriveAsync();

        await WatchAsync(8);
        await WatchAsync(1, isPaused: true);
        await WatchAsync(1);
        await WatchAsync(5, isPaused: true);
        await WatchAsync(1);
        await WatchAsync(5, hangs: true);
        await WatchAsync(2);

        // From 2.525, the last time of the own car. Each part can be a poll or two off.
        times[^1].ShouldBe(14.5, 2);
        times.Zip(times.Skip(1)).ShouldAllBe(pair => pair.Second > pair.First);
    }

    /// <summary>A driver without an id is only known to be the computer after a while, and the race can be over by then.</summary>
    [Fact]
    public async Task A_computer_driver_who_becomes_known_when_nothing_moves_any_more_is_in_the_result()
    {
        await DisposeSourceAsync();
        Begin(Options with { DriverIdWait = TimeSpan.FromSeconds(5) });
        await DriveAsync();
        Standings(await ShowAsync(WatchingRival(0.3f)))[^1].Drivers.Count.ShouldBe(2);

        var events = await ShowAsync(WatchingRival(0.3f), TimeSpan.FromSeconds(5));

        Standings(events)[^1].Drivers.Select(driver => driver.DisplayName).ShouldBe(["Kimi", "Rival", "Bot"]);
        (await ShowAsync(WatchingRival(0.3f))).ShouldBeEmpty();
    }

    /// <summary>The clock went on in the garage, so the new one is only behind that and not behind the last lap that was driven.</summary>
    [Fact]
    public async Task A_restart_in_a_pause_shows_by_the_clock_of_the_garage()
    {
        var recording = await DriveAsync(laps: 0);
        Standings(await ShowAsync(OwnCar(8000, 0.2f, laps: 0).InSessionMenu())).ShouldNotBeEmpty();
        await ShowAsync(OwnCar(8000, 0.2f, laps: 0).InSessionMenu().Paused());

        var events = await ShowAsync(OwnCar(2000, 0.01f, laps: 0));

        events.OfType<SessionEnded>().ShouldHaveSingleItem().RecordingId.ShouldBe(recording);
        Standings(events).ShouldAllBe(standings => standings.RecordingId != recording);
        events.OfType<TelemetrySampleReceived<RaceRoomReading>>().ShouldAllBe(one => one.Sample.RecordingId != recording);
    }

    [Theory]
    [InlineData("paused")]
    [InlineData("a replay")]
    [InlineData("a replay by its control")]
    [InlineData("the main menu")]
    public async Task It_stops_in(string where)
    {
        await DriveAsync();
        // The cars move, so that it is not the lack of that which stops it.
        R3ESharedRawBuilder Frame(float place) => where switch
        {
            "paused" => OwnCar(2000, place).InSessionMenu().Paused(),
            "a replay" => OwnCar(2000, place).InReplay(),
            "a replay by its control" => OwnCar(2000, place).Configure((ref R3ESharedRaw raw) => raw.ControlType = (int)R3EControlType.Replay),
            _ => OwnCar(0, place).InSessionMenu().WithSessionType(R3ESessionType.Unavailable),
        };

        object[] events = [.. await ShowAsync(Frame(0.2f)), .. await ShowAsync(Frame(0.3f)), .. await ShowAsync(Frame(0.4f))];

        events.OfType<ConnectionStateChanged>().ShouldHaveSingleItem().State.ShouldBe(ConnectionState.SessionSuspended);
        // The poll that was under way when the frame changed can be the last one on the track.
        Standings(events).ShouldAllBe(standings => standings.Drivers[1].TrackPositionFraction < 0.2f);
    }

    /// <summary>A race by laps has no time that is left, and one by time can stay at 0 after the clock has run out.</summary>
    [Theory]
    [InlineData(600)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task A_recording_lasts_as_long_as_the_cars_move(float left)
    {
        await DriveAsync();
        R3ESharedRawBuilder Frame(float place) => WatchingRival(place).Configure((ref R3ESharedRaw raw) => raw.SessionTimeRemaining = left);

        for (var minutes = 0; minutes < 12; minutes += 2)
        {
            var events = await ShowAsync(Frame(0.2f + minutes * 0.01f), TimeSpan.FromMinutes(2));
            Standings(events).ShouldHaveSingleItem();
            events.OfType<SessionEnded>().ShouldBeEmpty($"after {minutes} minutes");
        }

        // The game has quit, or everybody has parked.
        (await ShowAsync(Frame(0.3f), TimeSpan.FromMinutes(4))).ShouldBeEmpty();
        (await ShowAsync(Frame(0.3f), TimeSpan.FromMinutes(2))).OfType<SessionEnded>().ShouldHaveSingleItem();
    }

    /// <summary>The new race would land in the recording of the old one, also when its clock has passed the old one.</summary>
    [Fact]
    public async Task After_a_restart_nothing_is_sent_until_the_player_drives_a_new_recording()
    {
        var recording = await DriveAsync();
        Standings(await ShowAsync(WatchingRival(0.2f))).ShouldNotBeEmpty();

        object[] events =
        [
            .. await ShowAsync(WatchingRival(0.01f).WithDrivers(Field(0.01f, laps: 0))),
            .. await ShowAsync(WatchingRival(0.02f).WithDrivers(Field(0.02f, laps: 0))),
        ];
        events.ShouldBeEmpty();

        events =
        [
            .. await ShowAsync(OwnCar(9000, 0.03f, laps: 0)),
            .. await ShowAsync(OwnCar(9010, 0.04f, laps: 0)),
            .. await ShowAsync(OwnCar(9020, 0.05f, laps: 0)),
        ];

        events.OfType<SessionEnded>().ShouldHaveSingleItem().RecordingId.ShouldBe(recording);
        var next = events.OfType<SessionStarted>().ShouldHaveSingleItem().Session.RecordingId;
        next.ShouldNotBe(recording);
        Standings(events).ShouldNotBeEmpty();
        Standings(events).ShouldAllBe(standings => standings.RecordingId == next);
        events.OfType<LapCompleted>().ShouldBeEmpty();
    }

    /// <summary>Nobody has done a lap, and the clock has passed the old one, so only the time that is left has shown it.</summary>
    [Fact]
    public async Task A_restart_that_was_only_seen_while_watching_ends_the_recording()
    {
        var recording = await DriveAsync(laps: 0);
        R3ESharedRawBuilder Frame(float place, float left) => WatchingRival(place).WithDrivers(Field(place, laps: 0))
            .Configure((ref R3ESharedRaw raw) => raw.SessionTimeRemaining = left);
        await ShowAsync(Frame(0.5f, left: 500));
        (await ShowAsync(Frame(0.1f, left: 600))).ShouldBeEmpty();

        var events = await ShowAsync(OwnCar(9000, 0.2f, laps: 0));
        events = [.. events, .. await ShowAsync(OwnCar(9010, 0.21f, laps: 0))];

        events.OfType<SessionEnded>().ShouldHaveSingleItem().RecordingId.ShouldBe(recording);
        events.OfType<SessionStarted>().ShouldHaveSingleItem().Session.RecordingId.ShouldNotBe(recording);
    }

    /// <summary>In a pause the field is not looked at, but the laps of the player's own car still tell.</summary>
    [Fact]
    public async Task A_restart_in_a_pause_shows_by_the_players_laps()
    {
        var recording = await DriveAsync();
        await ShowAsync(OwnCar(1020, 0.12f).InSessionMenu().Paused());

        var events = await ShowAsync(OwnCar(9000, 0.01f, laps: 0));

        events.OfType<SessionEnded>().ShouldHaveSingleItem().RecordingId.ShouldBe(recording);
    }
}
