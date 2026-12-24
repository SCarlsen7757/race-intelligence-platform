using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.Plugins.Live;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Live.Contracts;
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
    private readonly Sent _sent = new();

    public PlayerTests() => _playhead = new Playhead(Recorded.Start, _clock);

    private Player Play(Recording recording) => new(recording, _playhead, _sent, Options.Create(new LiveOptions()), _clock);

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

    /// <summary>When each car crossed the line, on the game's clock.</summary>
    private List<(int Slot, int Lap, double At)> Crossings()
    {
        var crossings = new List<(int, int, double)>();
        foreach (var (before, after) in _sent.Standings.Zip(_sent.Standings.Skip(1)))
        {
            foreach (var car in after.Drivers)
            {
                if (before.Drivers.Single(other => other.SlotId == car.SlotId).CompletedLaps < car.CompletedLaps)
                {
                    crossings.Add((car.SlotId!.Value, car.CompletedLaps!.Value, after.SimulationTime!.Value));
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
        var player = Play(Recorded.Recording(seconds: 50));

        (await RunAsync(player, 50.0 / speed - 1)).ShouldBeTrue();
        (await RunAsync(player, 2)).ShouldBeFalse();

        var crossings = Crossings();
        // The other car starts on the lap before, two seconds from the line.
        crossings.Select(crossing => (crossing.Slot, crossing.Lap)).ShouldBe([(2, 1), (1, 2), (2, 2), (1, 3), (2, 3)]);
        double[] expected = [102, 120, 122, 140, 142];
        foreach (var (crossing, at) in crossings.Zip(expected))
        {
            crossing.At.ShouldBe(at, 0.1 * speed + 0.1);
        }

        // No more messages than at normal speed: at most ten a second of real time.
        _sent.Standings.Count.ShouldBeLessThanOrEqualTo(10 * 50 / speed + 2);
        _sent.Cars.Count.ShouldBeLessThanOrEqualTo(3 * 63 * 50 / speed);
    }

    [Fact]
    public async Task During_a_pause_the_same_timing_is_sent_about_once_a_second()
    {
        var player = Play(Recorded.Recording(seconds: 100));
        await RunAsync(player, 5);
        _playhead.Paused = true;
        await RunAsync(player, 0.5);
        _sent.Standings.Clear();
        _sent.Cars.Clear();

        await RunAsync(player, 60);

        _sent.Standings.Count.ShouldBeInRange(55, 62);
        _sent.Standings.Select(standings => standings.SimulationTime).Distinct().ShouldHaveSingleItem();
        _sent.Standings.Select(standings => standings.Drivers[0].TrackPositionFraction).Distinct().ShouldHaveSingleItem();
        _sent.Cars.ShouldBeEmpty();

        _playhead.Paused = false;
        await RunAsync(player, 1);
        (_playhead.Position - Recorded.Start).TotalSeconds.ShouldBe(6, 0.1);
    }

    [Fact]
    public async Task A_long_time_without_anything_recorded_is_skipped()
    {
        var player = Play(Recorded.Recording(
            [Recorded.Sample(0), Recorded.Sample(1), Recorded.Sample(600), Recorded.Sample(601)], []));

        (await RunAsync(player, 5)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_session_without_timing_shows_the_drivers_own_car_alone()
    {
        var player = Play(Recorded.Recording(seconds: 45, timing: false));

        await RunAsync(player, 50);

        _sent.Standings.ShouldAllBe(standings => standings.Drivers.Count == 1);
        Crossings().Select(crossing => crossing.Lap).ShouldBe([1, 2]);
        var last = _sent.Standings[^1].Drivers[0];
        last.DisplayName.ShouldBe("Driver 1");
        last.PreviousLapTime.ShouldBe(TimeSpan.FromSeconds(19));
        last.BestLapTime.ShouldBe(TimeSpan.FromSeconds(20), "the faster lap was not valid");
        last.CurrentLapTime.ShouldNotBeNull().TotalSeconds.ShouldBe(5, 0.1);
        last.GapToCarAhead.ShouldBeNull();
    }

    [Fact]
    public async Task The_telemetry_can_be_matched_to_the_drivers_row_and_no_account_id_is_sent()
    {
        var recording = Recorded.Recording(seconds: 2);
        await RunAsync(Play(recording), 1);

        recording.Session.SimSlotId.ShouldBe(_sent.Standings[0].Drivers.Single(car => car.DisplayName == "Driver 1").SlotId);
        recording.Session.SimDriverId.ShouldBeNull();
        _sent.Standings[0].Drivers.ShouldAllBe(car => car.SimDriverId == null);
        _sent.Cars.ShouldAllBe(car => car.SimDriverId == null);
    }

    [Fact]
    public void Telemetry_of_a_driver_who_is_not_in_the_timing_belongs_to_nobody_in_it()
    {
        var recorded = Recorded.Session(timing: true);
        recorded = recorded with { Entries =
            [
                Recorded.Entry(0) with { DisplayName = recorded.Session.PlayerName ?? recorded.Session.DriverName! },
                Recorded.Entry(2),
            ],
        };

        var recording = new Recording(
            recorded,
            Recorded.Read<RaceRoomTelemetrySample>([], sample => sample.Timestamp),
            Recorded.Read<TimingSnapshot>([], snapshot => snapshot.CapturedAtUtc));

        recording.Session.SimSlotId.ShouldBe(3);
    }

    [Fact]
    public async Task The_temperature_limits_come_once_and_only_for_the_tyres_on_the_car()
    {
        var recording = Recorded.Recording(seconds: 2);
        await recording.MoveToAsync(Recorded.At(1), TestContext.Current.CancellationToken);

        var reading = recording.TakeReading(Recorded.At(1)).ShouldNotBeNull();
        reading.OperatingWindows.ShouldNotBeNull().Select(window => (window.Corner, window.Compound))
            .ShouldBe([(Corner.FrontLeft, 2), (Corner.RearLeft, 4)]);
        reading.Clock.ShouldNotBeNull().SecondsRemaining.ShouldBe(599);
        recording.TakeReading(Recorded.At(1)).ShouldBeNull("it has been given already");

        await recording.MoveToAsync(Recorded.At(1.1), TestContext.Current.CancellationToken);
        recording.TakeReading(Recorded.At(1.1)).ShouldNotBeNull().OperatingWindows.ShouldBeNull();
    }

    private sealed class Sent : ILiveOutbox
    {
        public List<SessionStandings> Standings { get; } = [];
        public List<LiveCarFrame> Cars { get; } = [];
        public bool IsEnabled => true;

        public void PublishSessionStarted(SessionInfo session, string rosterFingerprint, int rosterSize)
        {
        }

        public void PublishStandings(SessionStandings standings) => Standings.Add(standings);

        public void PublishCar(LiveCarFrame frame) => Cars.Add(frame);

        public void PublishSessionEnded(Guid sessionId, string? reason)
        {
        }
    }
}
