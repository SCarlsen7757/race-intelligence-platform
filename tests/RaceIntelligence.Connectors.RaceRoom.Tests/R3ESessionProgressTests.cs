using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>Whether a session goes on and whether it has begun again, while the player doesn't drive.</summary>
public sealed class R3ESessionProgressTests
{
    private const int Me = 4242;
    private readonly R3ESessionProgress _progress = new();
    private TimeSpan _step = TimeSpan.FromSeconds(1);
    private DateTimeOffset _now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static R3EDriverData Car(int slot, int laps, float place = 0.5f, int user = -1) =>
        new R3EDriverDataBuilder().WithSlotId(slot).WithUserId(user).WithLapProgress(laps, place, 1).Build();

    /// <summary>A race with the player and two others, who have all done some laps.</summary>
    private static R3EDriverData[] Cars(int mine = 3, int second = 4, int third = 2, float place = 0.5f) =>
        [Car(0, mine, user: Me), Car(1, second, place), Car(2, third)];

    private bool Drive(int ticks = 1000, float left = 600, int laps = 3, R3EDriverData[]? cars = null) =>
        Follow(ticks, left, laps, cars, isOwnCar: true, isDriving: true);

    private bool SitInTheGarage(int ticks = 1000, float left = 600, int laps = 3, R3EDriverData[]? cars = null, int phase = 5) =>
        Follow(ticks, left, laps, cars, isOwnCar: true, isDriving: false, phase);

    /// <summary>The clock is 0 then, and the laps are those of the watched car.</summary>
    private bool Watch(float left = 600, R3EDriverData[]? cars = null, int phase = 5, bool isAwaited = false) =>
        Follow(ticks: 0, left, laps: 0, cars, isOwnCar: false, isDriving: false, phase, isAwaited);

    private bool Follow(int ticks, float left, int laps, R3EDriverData[]? cars, bool isOwnCar, bool isDriving, int phase = 5, bool isAwaited = false)
    {
        var raw = Block(ticks, left, laps, phase);
        _now += _step;
        // The player's car is always the first.
        return _progress.Follow(in raw, cars ?? Cars(), isOwnCar, ownCar: 0, isDriving, isAwaited, _now);
    }

    private static R3ESharedRaw Block(int ticks, float left, int laps = 3, int phase = 5) =>
        new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(ticks).WithCompletedLaps(laps)
            .WithSessionPhase((R3ESessionPhase)phase).Configure((ref R3ESharedRaw raw) => raw.SessionTimeRemaining = left).Build();

    [Fact]
    public void It_goes_on_when_the_clock_the_time_that_is_left_or_a_car_moves()
    {
        Drive();
        SitInTheGarage().ShouldBeFalse();
        SitInTheGarage(ticks: 1010).ShouldBeTrue();
        Watch().ShouldBeFalse("the clock is 0 while another car is watched, and has not moved.");
        Watch(left: 599).ShouldBeTrue();
        Watch(left: 599, Cars(place: 0.51f)).ShouldBeTrue();
        Watch(left: 599, Cars(place: 0.51f)).ShouldBeFalse();
        Watch(left: 599, Cars(second: 5, place: 0.51f)).ShouldBeTrue();
        _progress.HasBegunAgain.ShouldBeFalse();
    }

    /// <summary>The game can say it after everybody has stopped.</summary>
    [Fact]
    public void The_result_is_new_also_when_no_car_moves()
    {
        Drive();
        Watch();
        var finished = Cars();
        finished[1].FinishStatus = 1;

        Watch(cars: finished).ShouldBeTrue();
        Watch(cars: finished).ShouldBeFalse();
    }

    /// <summary>A race by laps has no time that is left, and one by time can stay at 0 after the clock has run out.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void The_cars_are_enough(float left)
    {
        Drive(left: left);
        Watch(left);

        Watch(left, Cars(place: 0.6f)).ShouldBeTrue();
        Watch(left, Cars(place: 0.6f)).ShouldBeFalse();
    }

    [Fact]
    public void Watching_somebody_with_fewer_laps_is_no_restart()
    {
        Drive();
        Watch(left: 590);
        SitInTheGarage(ticks: 5000, left: 580);

        _progress.HasBegunAgain.ShouldBeFalse();
    }

    /// <summary>Read just as the player goes to watch somebody, a block can be half of each.</summary>
    [Fact]
    public void A_clock_of_0_or_the_laps_of_another_car_in_the_players_block_are_no_restart()
    {
        Drive();
        SitInTheGarage(ticks: 0, laps: 1);
        Watch();
        SitInTheGarage(ticks: 1200);
        _progress.HasBegunAgain.ShouldBeFalse();

        SitInTheGarage(ticks: 0);
        SitInTheGarage(ticks: 8);
        _progress.HasBegunAgain.ShouldBeTrue("the clock is low after a restart also when the 0 was missed.");
    }

    [Theory]
    [InlineData("the clock goes back")]
    [InlineData("the player's laps are gone")]
    [InlineData("there is more time left")]
    public void A_restart_shows_in_the_garage(string by)
    {
        Drive();
        SitInTheGarage(ticks: 2000, left: 590);

        _ = by switch
        {
            "the clock goes back" => SitInTheGarage(ticks: 10, left: 589),
            "the player's laps are gone" => SitInTheGarage(ticks: 3000, left: 589, laps: 0, Cars(mine: 0)),
            _ => SitInTheGarage(ticks: 3000, left: 900),
        };

        _progress.HasBegunAgain.ShouldBeTrue();
        SitInTheGarage(ticks: 4000, left: 800);
        _progress.HasBegunAgain.ShouldBeTrue("it stays so until another recording begins.");
    }

    [Theory]
    [InlineData("there is more time left")]
    [InlineData("the player's laps are gone")]
    [InlineData("the laps of the others are gone")]
    public void A_restart_shows_while_another_car_is_watched(string by)
    {
        // Only one sign at a time: the player has laps in the case that is about them alone.
        var mine = by == "the player's laps are gone" ? 3 : 0;
        Drive(laps: mine, cars: Cars(mine));
        Watch(cars: Cars(mine));
        _progress.HasBegunAgain.ShouldBeFalse();

        _ = by switch
        {
            "there is more time left" => Watch(left: 900, Cars(mine: 0)),
            "the player's laps are gone" => Watch(cars: Cars(mine: 0)),
            _ => Watch(cars: Cars(mine: 0, second: 0, third: 0)),
        };

        _progress.HasBegunAgain.ShouldBeTrue();
    }

    [Fact]
    public void One_other_car_that_is_back_at_0_has_only_joined_again()
    {
        Drive();
        Watch(cars: Cars(second: 0));
        Watch(cars: [Car(0, 3, user: Me), Car(1, 0, user: 77), Car(2, 2)]);

        _progress.HasBegunAgain.ShouldBeFalse();
    }

    /// <summary>Then nobody has laps any more, and still it is only one who joined again.</summary>
    [Fact]
    public void The_only_car_with_laps_that_joins_again_is_no_restart()
    {
        Drive(laps: 0, cars: Cars(mine: 0, second: 4, third: 0));
        Watch(cars: Cars(mine: 0, second: 0, third: 0));

        _progress.HasBegunAgain.ShouldBeFalse();
    }

    /// <summary>The game can have the player's id on a car that was theirs, and give them another slot and livery.</summary>
    [Fact]
    public void The_players_laps_are_those_of_their_own_car_wherever_it_is()
    {
        R3EDriverData[] Field(int mine, int old) => [Car(5, mine, user: Me), Car(1, 4), Car(8, old, user: Me)];
        Drive(cars: Field(mine: 3, old: 2));
        Watch(cars: Field(mine: 3, old: 0));
        _progress.HasBegunAgain.ShouldBeFalse();

        Watch(cars: [Car(6, 0, user: Me), Car(1, 4)]);

        _progress.HasBegunAgain.ShouldBeTrue();
    }

    [Fact]
    public void The_same_cars_are_sent_again_while_somebody_is_not_known_yet()
    {
        Drive();
        Watch(isAwaited: true).ShouldBeTrue();
        Watch(isAwaited: true).ShouldBeTrue();
        _progress.HasMoved.ShouldBeFalse("nothing but the time to wait has passed.");
        Watch().ShouldBeFalse();
    }

    /// <summary>Two who join again some time apart are no restart, although neither has as many laps as before.</summary>
    [Fact]
    public void Others_who_join_again_one_after_the_other_are_no_restart()
    {
        Drive(laps: 0, cars: Cars(mine: 0, second: 5, third: 5));
        for (var second = 0; second < 15; second++)
        {
            Watch(cars: Cars(mine: 0, second: 0, third: 5));
        }

        Watch(cars: Cars(mine: 0, second: 1, third: 5));
        Watch(cars: Cars(mine: 0, second: 1, third: 0));

        _progress.HasBegunAgain.ShouldBeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_race_that_was_on_and_waits_for_its_start_has_begun_again(int phase)
    {
        Drive(laps: 0, cars: Cars(0, 0, 0));
        Watch(left: 500, Cars(0, 0, 0));

        Watch(left: 600, Cars(0, 0, 0), phase);

        _progress.HasBegunAgain.ShouldBeTrue();
    }

    /// <summary>The garage is about the player. Before the first start there is nothing to begin again.</summary>
    [Fact]
    public void The_garage_and_the_first_start_are_no_restart()
    {
        SitInTheGarage(phase: 2);
        SitInTheGarage(ticks: 1100, phase: 4);
        SitInTheGarage(ticks: 1200);
        SitInTheGarage(ticks: 1300, phase: 1);
        SitInTheGarage(ticks: 1400);

        _progress.HasBegunAgain.ShouldBeFalse();
    }

    /// <summary>It can come after the last look, such as in a pause.</summary>
    [Theory]
    [InlineData(7000, 590, true)]
    [InlineData(8100, 900, true)]
    [InlineData(8100, 590, false)]
    public void A_restart_shows_in_the_first_block_in_which_the_player_drives_again(int ticks, float left, bool isRestart)
    {
        Drive(ticks: 1000);
        SitInTheGarage(ticks: 8000, left: 595);

        var raw = Block(ticks, left);
        _progress.Return(in raw);

        _progress.HasBegunAgain.ShouldBe(isRestart);
    }

    /// <summary>The cars go back one after the other, and not between two looks.</summary>
    [Fact]
    public void A_restart_shows_also_when_the_laps_go_one_car_at_a_time()
    {
        Drive(laps: 0, cars: Cars(mine: 0));
        _step = TimeSpan.FromSeconds(0.1);
        Watch(cars: Cars(mine: 0, second: 0)).ShouldBeFalse("the others can follow, and then this is another race.");
        _progress.HasBegunAgain.ShouldBeFalse();

        Watch(cars: Cars(mine: 0, second: 0, third: 0));

        _progress.HasBegunAgain.ShouldBeTrue();
    }

    [Fact]
    public void Somebody_who_joins_again_only_holds_the_timing_for_a_moment()
    {
        Drive();
        _step = TimeSpan.FromSeconds(0.1);
        var sent = Enumerable.Range(0, 12).Select(_ => Watch(cars: Cars(second: 0))).ToList();

        // What was new meanwhile is sent then, although nothing has moved since.
        sent.ShouldBe([.. Enumerable.Repeat(false, 10), true, false]);
    }

    /// <summary>As the game showed it on 2026-12-30, when a session that was under way was joined.</summary>
    [Fact]
    public void What_the_game_shows_while_it_loads_is_no_restart_and_does_not_count_as_going_on()
    {
        Drive(ticks: 468_000, left: 3927);

        SitInTheGarage(ticks: 1, left: 5100, laps: 0, cars: [], phase: -1).ShouldBeFalse();
        SitInTheGarage(ticks: 468_476, left: 3926).ShouldBeTrue();

        _progress.HasBegunAgain.ShouldBeFalse();
    }

    /// <summary>It is not known what the game gives as the time that is left then, and the result may not be lost.</summary>
    [Fact]
    public void More_time_after_the_flag_or_when_the_clock_has_run_out_is_no_restart()
    {
        Drive(left: 2);
        Watch(left: 0);
        Watch(left: 60);
        Watch(left: 120, phase: 6);

        _progress.HasBegunAgain.ShouldBeFalse();
    }

    /// <summary>Nobody has to wait for the others then, as the clock tells whether it is another race.</summary>
    [Fact]
    public void While_driving_the_timing_goes_on_when_somebody_joins_again()
    {
        Drive();
        Drive(ticks: 2000, cars: Cars(second: 0)).ShouldBeTrue();
    }

    [Fact]
    public void While_driving_a_restart_is_left_to_the_clock_of_the_session()
    {
        Drive();
        Drive(ticks: 5, left: 900, laps: 0, cars: Cars(0, 0, 0));

        _progress.HasBegunAgain.ShouldBeFalse();
    }
}
