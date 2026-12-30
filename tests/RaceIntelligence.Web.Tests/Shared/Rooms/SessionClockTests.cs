using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Rooms;
using RaceIntelligence.Web.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Web.Tests.Shared.Rooms;

/// <summary>The time that laps and gaps are measured in.</summary>
public class SessionClockTests
{
    private static readonly Guid Mine = Guid.NewGuid();
    private static readonly Guid Yours = Guid.NewGuid();

    private readonly SessionClock _clock = new();
    private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

    private double After(double passed, double? gameTime, float place = 0.5f, Guid? session = null)
    {
        _now += TimeSpan.FromSeconds(passed);
        _clock.Advance(
            new SessionStandings
            {
                RecordingId = session ?? Mine,
                CapturedAtUtc = _now,
                SimulationTime = gameTime,
                Drivers = [LiveDtoFactory.Standing(simDriverId: "1", position: 1) with { TrackPositionFraction = place }],
            },
            _now);

        return Math.Round(_clock.Seconds, 6);
    }

    [Fact]
    public void It_follows_the_game_and_not_when_the_updates_arrive()
    {
        After(0, gameTime: 700).ShouldBe(0);
        After(0.4, gameTime: 700.1).ShouldBe(0.1);
        After(0.01, gameTime: 700.2).ShouldBe(0.2);
    }

    [Fact]
    public void A_fast_replay_runs_as_fast_as_its_cars()
    {
        After(0, gameTime: 10);

        After(1, gameTime: 14).ShouldBe(4);
    }

    [Fact]
    public void It_stands_still_while_the_game_is_paused()
    {
        After(0, gameTime: 10);
        After(1, gameTime: 11);
        After(600, gameTime: 11).ShouldBe(1);

        After(0.1, gameTime: 11.1, place: 0.51f).ShouldBe(1.1);
    }

    /// <summary>Two collectors started their games at different times, and one of them leaves.</summary>
    [Fact]
    public void It_carries_on_when_another_collector_takes_over()
    {
        After(0, gameTime: 5_000);
        After(1, gameTime: 5_001);

        After(0.1, gameTime: 80, session: Yours).ShouldBe(1.1);
        After(0.5, gameTime: 80.4, session: Yours).ShouldBe(1.5);
    }

    /// <summary>In a pause everybody sends once a second, and somebody else can be the first each time.</summary>
    [Fact]
    public void In_a_replay_it_does_not_matter_who_sends()
    {
        var clock = new SessionClock(sharedTime: true);
        See(Mine, at: 0, gameTime: 10);
        See(Yours, at: 1, gameTime: 14);
        See(Mine, at: 2, gameTime: 14);
        See(Yours, at: 3, gameTime: 14);
        clock.Seconds.ShouldBe(4);

        // One that was on its way for longer than that of the other.
        See(Mine, at: 3.1, gameTime: 13);
        See(Mine, at: 3.2, gameTime: 15);
        clock.Seconds.ShouldBe(5);

        void See(Guid recording, double at, double gameTime) => clock.Advance(
            new SessionStandings
            {
                RecordingId = recording,
                CapturedAtUtc = DateTimeOffset.UnixEpoch,
                SimulationTime = gameTime,
                Drivers = [LiveDtoFactory.Standing(simDriverId: "1", position: 1)],
            },
            DateTimeOffset.UnixEpoch.AddSeconds(at));
    }

    [Fact]
    public void A_view_from_before_the_last_one_does_not_move_it()
    {
        After(0, gameTime: 5_000);
        After(1, gameTime: 5_001);

        After(-0.08, gameTime: 80, session: Yours).ShouldBe(1);
        After(0.1, gameTime: 80.1, session: Yours).ShouldBe(1.02);
        After(0.1, gameTime: 80.2, session: Yours).ShouldBe(1.12);
    }

    [Fact]
    public void It_waits_when_the_session_starts_again()
    {
        After(0, gameTime: 300);
        After(1, gameTime: 301);

        After(1, gameTime: 2).ShouldBe(1);
        After(1, gameTime: 3).ShouldBe(2);
    }

    [Fact]
    public void Without_a_time_from_the_game_it_uses_the_hubs()
    {
        After(0, gameTime: null).ShouldBe(0);

        After(2, gameTime: null).ShouldBe(2);
    }

    /// <summary>Somebody who watches another car sends no time.</summary>
    [Fact]
    public void It_goes_on_while_the_game_gives_no_time_for_a_while()
    {
        After(0, gameTime: 700);
        After(1, gameTime: 701).ShouldBe(1);

        After(0.5, gameTime: null).ShouldBe(1.5);
        After(60, gameTime: null).ShouldBe(61.5);
        After(0.5, gameTime: 762).ShouldBe(62);
        After(0.7, gameTime: 762.5).ShouldBe(62.5);
    }

    /// <summary>A driver in a menu may still see the others race.</summary>
    [Fact]
    public void It_uses_the_hubs_time_when_the_cars_move_and_the_games_does_not()
    {
        After(0, gameTime: 10, place: 0.10f);
        After(0.6, gameTime: 10, place: 0.11f).ShouldBe(0);
        After(0.6, gameTime: 10, place: 0.12f).ShouldBe(1.2);
        After(0.1, gameTime: 10, place: 0.13f).ShouldBe(1.3);

        After(0.1, gameTime: 10.1, place: 0.14f).ShouldBe(1.4);
    }

    [Fact]
    public void A_game_whose_time_catches_up_is_not_counted_twice()
    {
        After(0, gameTime: 10, place: 0.10f);
        After(1.2, gameTime: 10, place: 0.12f).ShouldBe(1.2);

        After(0.1, gameTime: 11.3, place: 0.13f).ShouldBe(1.3);
        After(0.1, gameTime: 11.4, place: 0.14f).ShouldBe(1.4);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_time_that_is_no_number_is_no_time(double gameTime)
    {
        After(0, gameTime: 10);

        After(0.1, gameTime).ShouldBe(0.1);
        After(0.1, gameTime: 10.2).ShouldBe(0.2);
        After(0.5, gameTime: 11.2).ShouldBe(1.2);
    }

    [Fact]
    public void A_car_that_leaves_a_paused_game_does_not_move_the_time()
    {
        SessionStandings Of(params string[] drivers) => new()
        {
            RecordingId = Mine,
            CapturedAtUtc = _now,
            SimulationTime = 10,
            Drivers = [.. drivers.Select((id, i) =>
                LiveDtoFactory.Standing(simDriverId: id, position: i + 1) with { TrackPositionFraction = int.Parse(id) / 10f })],
        };

        _clock.Advance(Of("1", "2", "3"), _now);
        _clock.Advance(Of("3", "1"), _now.AddSeconds(30));

        _clock.Seconds.ShouldBe(0);
    }

    /// <summary>The game may write a car's place just before its time.</summary>
    [Fact]
    public void A_place_that_comes_before_its_time_counts_once()
    {
        After(0, gameTime: 10, place: 0.10f);
        After(0.1, gameTime: 10, place: 0.11f).ShouldBe(0);

        After(0.1, gameTime: 10.2, place: 0.12f).ShouldBe(0.2);
    }

    [Fact]
    public void Two_collectors_with_equally_many_cars_do_not_take_turns()
    {
        var hub = new LiveHubFixture();
        var first = LiveDtoFactory.Identity();
        var second = LiveDtoFactory.Identity();
        var room = hub.Rooms.Announce(first, LiveDtoFactory.SessionFrame(Mine))!;
        hub.Rooms.Place(second, LiveDtoFactory.SessionFrame(Yours), room);
        TowerSnapshotMessage Report(LivePublisherIdentity from, Guid session, double gameTime, string leader)
        {
            hub.Time.Advance(TimeSpan.FromMilliseconds(50));
            hub.Rooms.ApplyStandings(from, LiveDtoFactory.StandingsFrameOf(
                session, LiveDtoFactory.Driver(simDriverId: "1", displayName: leader, position: 1)) with
            {
                SimulationTime = gameTime,
            });

            return room.Snapshot(hub.Time.GetUtcNow()).ShouldNotBeNull();
        }

        for (var i = 0; i < 5; i++)
        {
            Report(first, Mine, 500 + (i / 10d), "first");
            var tower = Report(second, Yours, 20 + (i / 10d), "second");
            tower.Drivers.ShouldHaveSingleItem().DisplayName.ShouldBe("first");
            tower.SessionSeconds.ShouldBe(i / 10d, tolerance: 1e-6);
        }

        // The first one has gone quiet. Nobody waits three seconds for it.
        for (var i = 5; i < 16; i++)
        {
            Report(second, Yours, 20 + (i / 20d), "second");
        }

        var after = Report(second, Yours, 20.8, "second");
        after.Drivers.ShouldHaveSingleItem().DisplayName.ShouldBe("second");
        after.SessionSeconds.ShouldBe(1.05, tolerance: 1e-6);
    }
}
