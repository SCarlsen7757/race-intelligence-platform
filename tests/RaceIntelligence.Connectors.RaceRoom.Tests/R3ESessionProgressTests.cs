using RaceIntelligence.Connectors.RaceRoom.Interop;
using RaceIntelligence.Connectors.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Connectors.RaceRoom.Tests;

/// <summary>Whether a session goes on and whether it has begun again, while the player doesn't drive.</summary>
public sealed class R3ESessionProgressTests
{
    private const int Me = 4242;
    private readonly R3ESessionProgress _progress = new(Me.ToString());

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
    private bool Watch(float left = 600, R3EDriverData[]? cars = null, int phase = 5) =>
        Follow(ticks: 0, left, laps: 0, cars, isOwnCar: false, isDriving: false, phase);

    private bool Follow(int ticks, float left, int laps, R3EDriverData[]? cars, bool isOwnCar, bool isDriving, int phase = 5)
    {
        var raw = new R3ESharedRawBuilder().InRaceSession("Track", "Layout").WithTicks(ticks).WithCompletedLaps(laps)
            .WithSessionPhase((R3ESessionPhase)phase).Configure((ref R3ESharedRaw raw) => raw.SessionTimeRemaining = left).Build();
        return _progress.Follow(in raw, cars ?? Cars(), isOwnCar, isDriving);
    }

    [Fact]
    public void It_goes_on_when_the_clock_the_time_that_is_left_or_a_car_moves()
    {
        Drive();
        SitInTheGarage().ShouldBeFalse();
        SitInTheGarage(ticks: 1010).ShouldBeTrue();
        Watch().ShouldBeTrue("the clock went to 0.");
        Watch().ShouldBeFalse();
        Watch(left: 599).ShouldBeTrue();
        Watch(left: 599, Cars(place: 0.51f)).ShouldBeTrue();
        Watch(left: 599, Cars(place: 0.51f)).ShouldBeFalse();
        Watch(left: 599, Cars(second: 5, place: 0.51f)).ShouldBeTrue();
        _progress.HasBegunAgain.ShouldBeFalse();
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
        Drive(laps: 0, cars: Cars(mine: by == "the player's laps are gone" ? 3 : 0));
        Watch();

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

    /// <summary>The cars go back one after the other, and not between two looks.</summary>
    [Fact]
    public void A_restart_shows_also_when_the_laps_go_one_car_at_a_time()
    {
        Drive(laps: 0, cars: Cars(mine: 0));
        Watch(cars: Cars(mine: 0, second: 0));
        _progress.HasBegunAgain.ShouldBeFalse();

        Watch(cars: Cars(mine: 0, second: 0, third: 0));

        _progress.HasBegunAgain.ShouldBeTrue();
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

    [Fact]
    public void While_driving_a_restart_is_left_to_the_clock_of_the_session()
    {
        Drive();
        Drive(ticks: 5, left: 900, laps: 0, cars: Cars(0, 0, 0));

        _progress.HasBegunAgain.ShouldBeFalse();
    }
}
