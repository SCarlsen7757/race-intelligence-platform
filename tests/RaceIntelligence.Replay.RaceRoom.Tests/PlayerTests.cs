using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Live.Contracts.Publish;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Replay.RaceRoom.Playback;
using RaceIntelligence.Replay.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Replay.RaceRoom.Tests;

public sealed class PlayerTests
{
    private readonly FakeTimeProvider _clock = new(Recorded.Start.AddDays(1));
    private readonly Playhead _playhead;
    private readonly Dictionary<Guid, Sent> _all = [];

    /// <summary>What the first driver sent.</summary>
    private Sent SentByFirst => _all[Recorded.RecordingId];

    public PlayerTests() => _playhead = new Playhead(Recorded.Start, _clock);

    private Player Play(RecordedSession session) => new(
        session, _playhead, recording => _all[recording.Session.RecordingId] = new Sent(), Options.Create(new LiveOptions()), _clock);

    /// <summary>Lets real time pass. Returns whether there is more to play.</summary>
    private async Task<bool> RunAsync(Player player, double seconds)
    {
        var more = true;
        for (var end = _clock.GetUtcNow().AddSeconds(seconds); more && _clock.GetUtcNow() < end;)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(16));
            more = await player.StepAsync(TestContext.Current.CancellationToken);
        }

        return more;
    }

    /// <summary>From their name, as a driver has no number in the session.</summary>
    private static int NumberOf(DriverStanding car) => car.DisplayName[^1] - '0';

    /// <summary>When each car crossed the line, on the game's clock.</summary>
    private List<(int Car, int Lap, double At)> Crossings()
    {
        var crossings = new List<(int, int, double)>();
        foreach (var (before, after) in SentByFirst.Standings.Zip(SentByFirst.Standings.Skip(1)))
        {
            foreach (var car in after.Drivers)
            {
                if (before.Drivers.Single(other => other.SimDriverId == car.SimDriverId).CompletedLaps < car.CompletedLaps)
                {
                    crossings.Add((NumberOf(car), car.CompletedLaps!.Value, after.SimulationTime!.Value));
                }
            }
        }

        return crossings;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Faster_takes_less_time_and_shows_the_same_race(int speed)
    {
        _playhead.Speed = speed;
        var player = Play(Recorded.Playing(seconds: 50));

        (await RunAsync(player, 50.0 / speed - 1)).ShouldBeTrue();
        (await RunAsync(player, 2)).ShouldBeFalse();

        var crossings = Crossings();
        // The other car starts on the lap before, two seconds from the line.
        crossings.Select(crossing => (crossing.Car, crossing.Lap)).ShouldBe([(2, 1), (1, 2), (2, 2), (1, 3), (2, 3)]);
        double[] expected = [102, 120, 122, 140, 142];
        foreach (var (crossing, at) in crossings.Zip(expected))
        {
            crossing.At.ShouldBe(at, 0.1 * speed + 0.1);
        }

        // No more messages than at normal speed: at most ten a second of real time.
        SentByFirst.Standings.Count.ShouldBeLessThanOrEqualTo(10 * 50 / speed + 2);
        SentByFirst.Cars.Count.ShouldBeLessThanOrEqualTo(3 * 63 * 50 / speed);
    }

    /// <summary>The game gives no time while the driver watches another car.</summary>
    [Fact]
    public async Task The_time_goes_on_where_the_game_gave_none()
    {
        var timing = Enumerable.Range(0, 61).Select(Recorded.Snapshot)
            .Select(snapshot => snapshot.SnapshotNumber is > 20 and < 40 ? snapshot with { SimulationTime = null } : snapshot);
        var player = Play(Recorded.Playing([.. Enumerable.Range(0, 500).Select(i => Recorded.Sample(i / 50.0))], [.. timing]));

        await RunAsync(player, 35);

        SentByFirst.Standings.Count.ShouldBeGreaterThan(250);
        // The cars move all the time, so the clock has to as well. The last snapshot has nothing after it.
        var moving = SentByFirst.Standings.TakeWhile(standings => standings.CapturedAtUtc < Recorded.At(29.5)).ToList();
        foreach (var (before, after) in moving.Zip(moving.Skip(1)))
        {
            (after.SimulationTime!.Value - before.SimulationTime!.Value).ShouldBe((after.CapturedAtUtc - before.CapturedAtUtc).TotalSeconds, 0.01);
        }
    }

    /// <summary>
    /// The driver watches from the very first moment, or pauses for half a minute while they watch. The hub would show the one
    /// as a jump, and wait for the clock after the other.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(20, 30)]
    public async Task The_time_never_jumps_or_stands_still_around_a_part_without_one(int lastWithTime, int pause)
    {
        // The game's own clock stands still in the pause.
        var timing = Enumerable.Range(0, 81).Select(Recorded.Snapshot).Select(snapshot => snapshot with
        {
            CapturedAtUtc = snapshot.CapturedAtUtc.AddSeconds(snapshot.SnapshotNumber > 30 ? pause : 0),
            SimulationTime = snapshot.SnapshotNumber > lastWithTime && snapshot.SnapshotNumber < 50 ? null : 700 + snapshot.SnapshotNumber * 0.5,
        });
        var player = Play(Recorded.Playing([Recorded.Sample(0)], [.. timing]));

        await RunAsync(player, 38);

        var times = SentByFirst.Standings.Select(standings => standings.SimulationTime!.Value).ToList();
        times.Zip(times.Skip(1), (before, after) => after - before).ShouldAllBe(step => step >= 0 && step <= 0.6);
        (times[^1] - times[0]).ShouldBe(38, 1.5);
        // It stands still for no longer than the end of the pause is waited for.
        var still = 0;
        times.Zip(times.Skip(1), (before, after) => still = after - before < 0.001 ? still + 1 : 0).Max().ShouldBeLessThan(5);
    }

    [Fact]
    public async Task During_a_pause_the_same_timing_is_sent_about_once_a_second()
    {
        var player = Play(Recorded.Playing(seconds: 100));
        await RunAsync(player, 5);
        _playhead.Paused = true;
        await RunAsync(player, 0.5);
        SentByFirst.Standings.Clear();
        SentByFirst.Cars.Clear();

        await RunAsync(player, 60);

        SentByFirst.Standings.Count.ShouldBeInRange(55, 62);
        SentByFirst.Standings.Select(standings => standings.SimulationTime).Distinct().ShouldHaveSingleItem();
        SentByFirst.Standings.Select(standings => standings.Drivers[0].TrackPositionFraction).Distinct().ShouldHaveSingleItem();
        SentByFirst.Cars.ShouldBeEmpty();

        _playhead.Paused = false;
        await RunAsync(player, 1);
        (_playhead.Position - Recorded.Start).TotalSeconds.ShouldBe(6, 0.1);
    }

    [Fact]
    public async Task A_long_time_without_anything_recorded_is_skipped()
    {
        var player = Play(Recorded.Playing(
            [Recorded.Sample(0), Recorded.Sample(1), Recorded.Sample(600), Recorded.Sample(601)], []));

        (await RunAsync(player, 5)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_session_without_timing_shows_the_drivers_own_car_alone()
    {
        var player = Play(Recorded.Playing(seconds: 45, timing: false));

        await RunAsync(player, 50);

        SentByFirst.Standings.ShouldAllBe(standings => standings.Drivers.Count == 1);
        Crossings().Select(crossing => crossing.Lap).ShouldBe([1, 2]);
        var last = SentByFirst.Standings[^1].Drivers[0];
        last.DisplayName.ShouldBe("Driver 1");
        last.PreviousLapTime.ShouldBe(TimeSpan.FromSeconds(19));
        last.BestLapTime.ShouldBe(TimeSpan.FromSeconds(20), "the faster lap was not valid");
        last.CurrentLapTime.ShouldNotBeNull().TotalSeconds.ShouldBe(5, 0.1);
        last.GapToCarAhead.ShouldBeNull();
    }

    [Fact]
    public async Task The_telemetry_can_be_matched_to_the_drivers_row_and_no_account_id_is_sent()
    {
        var session = Recorded.Playing(seconds: 2);
        await RunAsync(Play(session), 1);

        var recording = session.Recordings.ShouldHaveSingleItem();
        recording.Session.SimDriverId.ShouldBe(SentByFirst.Standings[0].Drivers.Single(car => car.DisplayName == "Driver 1").SimDriverId);
        SentByFirst.Standings[0].Drivers.Select(car => car.SimDriverId)
            .ShouldBe(new[] { 1, 2 }.Select(number => RecordedSession.IdOf(Recorded.DriverOf(number))), "they are ours, and not the game's");
    }

    [Fact]
    public void Telemetry_of_a_driver_who_is_not_in_the_timing_belongs_to_nobody_in_it()
    {
        var stored = Recorded.Stored();
        var namesake = Recorded.Driver(0);
        namesake = namesake with { Entry = namesake.Entry with { DisplayName = stored.DriverName! } };

        var session = new RecordedSession(
            Recorded.Session(stored),
            [namesake, Recorded.Driver(2)],
            [Recorded.Telemetry(stored, 0, 1)],
            _ => Recorded.Read<RaceRoomTelemetrySample>([], sample => sample.Timestamp),
            Recorded.Read<TimingSnapshot>([], snapshot => snapshot.CapturedAtUtc));

        // The others are 0 and 2.
        session.Recordings.ShouldHaveSingleItem().Session.SimDriverId.ShouldBe(RecordedSession.IdOf(Recorded.DriverOf(1)));
    }

    /// <summary>The hub closes the connection of whoever sends somebody twice.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Somebody_who_recorded_twice_at_the_same_time_is_there_once(bool timing)
    {
        var session = Recorded.Playing(seconds: 2, timing, (Recorded.Stored(), 0, 2), (Recorded.Stored(id: Guid.CreateVersion7()), 0, 2));

        await RunAsync(Play(session), 1);

        SentByFirst.Standings.ShouldNotBeEmpty();
        SentByFirst.Standings.ShouldAllBe(standings => standings.Drivers.Select(driver => driver.SimDriverId).Distinct().Count() == standings.Drivers.Count);
        session.Drivers[0].ShouldBe(new ReplayDriver(1, RecordedSession.IdOf(Recorded.DriverOf(1))));
        session.Drivers.Select(driver => driver.EntryNumber).ShouldBe(timing ? [1, 2] : [1]);
    }

    [Fact]
    public async Task A_computer_driver_is_marked()
    {
        var (own, computer) = (Recorded.Driver(1), Recorded.Driver(2));
        computer = computer with { Entry = computer.Entry with { IsComputer = true } };
        var session = new RecordedSession(
            Recorded.Session(Recorded.Stored()),
            [own, computer],
            [Recorded.Telemetry(Recorded.Stored(), 0, 1)],
            _ => Recorded.Read([Recorded.Sample(0), Recorded.Sample(1)], sample => sample.Timestamp),
            Recorded.Read([Recorded.Snapshot(0)], one => one.CapturedAtUtc));

        await RunAsync(Play(session), 0.5);

        SentByFirst.Standings[0].Drivers.Select(car => (car.DisplayName, car.IsComputer)).ShouldBe([("Driver 1", false), ("Driver 2", true)]);
    }

    [Fact]
    public async Task The_temperature_limits_come_once_and_only_for_the_tyres_on_the_car()
    {
        var session = Recorded.Playing(seconds: 2);
        var recording = session.Recordings.ShouldHaveSingleItem();
        await session.MoveToAsync(Recorded.At(1), TestContext.Current.CancellationToken);

        var reading = recording.TakeReading(session.ClockAt(Recorded.At(1))).ShouldNotBeNull();
        reading.OperatingWindows.ShouldNotBeNull().Select(window => (window.Corner, window.Compound))
            .ShouldBe([(Corner.FrontLeft, 2), (Corner.RearLeft, 4)]);
        reading.Clock.ShouldNotBeNull().SecondsRemaining.ShouldBe(599);
        recording.TakeReading(null).ShouldBeNull("it has been given already");

        await session.MoveToAsync(Recorded.At(1.1), TestContext.Current.CancellationToken);
        recording.TakeReading(null).ShouldNotBeNull().OperatingWindows.ShouldBeNull();
    }

    private static readonly Guid Second = Guid.Parse("0198b1f0-0000-7000-8000-000000000002");
    private static readonly Guid Third = Guid.Parse("0198b1f0-0000-7000-8000-000000000003");

    private static double PlaceOf(LiveCarFrame frame) =>
JsonElement.Parse(frame.Payload.Span).GetProperty("trackPositionFraction").GetDouble();

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 1)]
    [InlineData(-5, 4)]
    public async Task Everybodys_telemetry_is_from_where_their_car_is_in_the_timing(double clockAhead, int speed)
    {
        _playhead.Speed = speed;
        var player = Play(Recorded.Playing(
            30, timing: true, (Recorded.Stored(), 0, 30), (Recorded.Stored(entry: 2, Second, clockAhead), 0, 30)));

        for (var i = 0; i < 20; i++)
        {
            await RunAsync(player, 1.0 / speed);
            foreach (var (sent, number) in ((Sent, int)[])[(SentByFirst, 1), (_all[Second], 2)])
            {
                var standings = sent.Standings[^1];
                standings.Drivers.Select(NumberOf).ShouldBe([1, 2]);
                var car = sent.Cars.FindLast(frame => frame.Rate is LiveRate.Fast).ShouldNotBeNull();
                // At most the time between two standings apart.
                var apart = Math.IEEERemainder(PlaceOf(car) - standings.Drivers.Single(one => NumberOf(one) == number).TrackPositionFraction!.Value, 1);
                Math.Abs(apart).ShouldBeLessThan(0.15 * speed / Recorded.LapSeconds);
                (car.CapturedAtUtc - _playhead.Position).Duration().TotalSeconds.ShouldBeLessThan(0.05 * speed);
            }
        }

        SentByFirst.Session.ShouldNotBeNull().SimDriverId.ShouldBe(RecordedSession.IdOf(Recorded.DriverOf(1)));
        _all[Second].Session.ShouldNotBeNull().SimDriverId.ShouldBe(RecordedSession.IdOf(Recorded.DriverOf(2)));
        _all[Second].Standings.ShouldAllBe(standings => standings.RecordingId == Second);
        _all[Second].Standings.Select(standings => standings.SimulationTime).ShouldBe(SentByFirst.Standings.Select(standings => standings.SimulationTime));
    }

    [Fact]
    public async Task Drivers_come_and_go_as_they_did_and_somebody_always_sends_the_timing()
    {
        // The first left and came back. The second was only there in the middle.
        var player = Play(Recorded.Playing(
            60, timing: true, (Recorded.Stored(), 5, 20), (Recorded.Stored(entry: 2, Second), 10, 30), (Recorded.Stored(entry: 1, Third), 40, 50)));
        var sent = new List<string>();
        var present = "";
        while (await RunAsync(player, 0.5))
        {
            // Nobody is in the session with two connections, as the hub would not know which one to show.
            var now = string.Concat(_all.Values.Select((one, i) => one.Session is null ? "" : $"{i + 1}"));
            if (now != present)
            {
                present = now;
                sent.Add($"{Math.Floor((_playhead.Position - Recorded.Start).TotalSeconds)}: {now}");
            }

            foreach (var one in _all.Values.Where(one => one.Session is not null))
            {
                one.Standings[^1].CapturedAtUtc.ShouldBeGreaterThan(_playhead.Position.AddSeconds(-0.2));
            }
        }

        // Nobody was recording at first, from 30 to 40, and at the end.
        sent.ShouldBe(["0: 1", "10: 12", "20: 2", "40: 3"], StringComparer.Ordinal);
        _all.Values.ShouldAllBe(one => one.SentWithoutSession == 0);
    }

    [Fact]
    public async Task Everything_that_was_recorded_is_sent_and_only_one_stays_for_the_timing()
    {
        // The third only recorded for a moment, which is over before anything is sent at this speed.
        var player = Play(Recorded.Playing(
            30, timing: true, (Recorded.Stored(), 0, 10), (Recorded.Stored(entry: 2, Second), 0, 10), (Recorded.Stored(entry: 3, Third), 5.02, 5.04)));
        _playhead.Speed = 4;

        await RunAsync(player, 5);

        _all.Values.Count(one => one.Session is not null).ShouldBe(1);
        foreach (var (sent, end) in ((Sent, double)[])[(SentByFirst, 10), (_all[Second], 10), (_all[Third], 5.04)])
        {
            sent.Cars.Max(frame => frame.CapturedAtUtc).ShouldBe(Recorded.At(end));
        }
    }

    [Fact]
    public async Task Who_is_not_in_the_timing_has_their_own_car_while_they_record()
    {
        var player = Play(Recorded.Playing(
            20, timing: true, (Recorded.Stored(), 0, 20), (Recorded.Stored(entry: 3, Third), 5, 10)));

        await RunAsync(player, 4);
        Cars().ShouldBe([1, 2]);
        await RunAsync(player, 4);
        Cars().ShouldBe([1, 2, 3]);
        await RunAsync(player, 4);
        Cars().ShouldBe([1, 2]);

        IEnumerable<int> Cars() => SentByFirst.Standings[^1].Drivers.Select(NumberOf);
    }

    [Fact]
    public async Task Without_timing_a_driver_who_came_back_is_there_once()
    {
        var player = Play(Recorded.Playing(
            20, timing: false, (Recorded.Stored(), 0, 10), (Recorded.Stored(id: Third), 11, 20)));

        while (await RunAsync(player, 0.1))
        {
        }

        _all.Values.SelectMany(sent => sent.Standings).ShouldAllBe(standings => standings.Drivers.Count == 1);
        _all[Third].Standings.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Without_timing_the_cars_of_everybody_who_recorded_are_shown_together()
    {
        var player = Play(Recorded.Playing(
            10, timing: false, (Recorded.Stored(), 0, 10), (Recorded.Stored(entry: 2, Second), 0, 10)));

        await RunAsync(player, 5);

        foreach (var standings in new[] { SentByFirst, _all[Second] }.Select(sent => sent.Standings[^1]))
        {
            standings.Drivers.Select(car => car.DisplayName).ShouldBe(["Driver 1", "Driver 2"]);
            standings.Drivers.Select(car => car.SimDriverId).Distinct().Count().ShouldBe(2);
            standings.SimulationTime.ShouldNotBeNull().ShouldBe(5, 0.2);
        }
    }

    private sealed class Sent : ILiveOutbox
    {
        public SessionInfo? Session { get; private set; }
        public int SentWithoutSession { get; private set; }
        public List<SessionStandings> Standings { get; } = [];
        public List<LiveCarFrame> Cars { get; } = [];
        public void PublishSessionStarted(SessionInfo session) => Session = session;

        public void PublishStandings(SessionStandings standings)
        {
            SentWithoutSession += Session?.RecordingId == standings.RecordingId ? 0 : 1;
            Standings.Add(standings);
        }

        public void PublishCar(LiveCarFrame frame)
        {
            SentWithoutSession += Session?.RecordingId == frame.RecordingId ? 0 : 1;
            Cars.Add(frame);
        }

        public void PublishSessionEnded(Guid recordingId) => Session = null;
    }
}
