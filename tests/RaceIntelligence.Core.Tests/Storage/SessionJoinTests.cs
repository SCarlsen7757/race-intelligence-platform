using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using Shouldly;

namespace RaceIntelligence.Core.Tests.Storage;

public sealed class SessionJoinTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private const double LapSeconds = 90;

    /// <summary>A car that crosses the line for the first time after a lap, and so many seconds after the leader.</summary>
    /// <param name="ahead">How far the clock of whoever sees it is ahead, in seconds.</param>
    private static TimedCar Car(string name, double behind, int laps = 5, int from = 1, double ahead = 0, bool records = false, double lapSeconds = LapSeconds)
    {
        DateTimeOffset At(double lap) => Noon.AddSeconds(lap * lapSeconds + behind + ahead);
        return new(
            new SessionEntry
            {
                EntryNumber = 0,
                DisplayName = name,
                CarNumber = 7,
                SimCarId = "car",
                CompletedLaps = from + laps - 1,
                FirstSeenAtUtc = At(from - 0.5),
                LastSeenAtUtc = At(from + laps - 0.5),
            },
            records ? [Guid.CreateVersion7()] : [],
            [.. Enumerable.Range(from, laps).Select(lap => new TimedLap
            {
                EntryNumber = 0, LapNumber = lap, CrossedAtUtc = At(lap), LapTimeMs = (float)lapSeconds * 1000,
            })],
            []);
    }

    /// <summary>What Anna's collector has of a race with Bo and Computer, or what Bo's has.</summary>
    private static TimedCar[] SeenBy(string name, double ahead = 0, double later = 0, int laps = 5, double lapSeconds = LapSeconds) =>
    [
        Car("Anna", later, laps, ahead: ahead, records: name == "Anna", lapSeconds: lapSeconds),
        Car("Bo", later + 3, laps, ahead: ahead, records: name == "Bo", lapSeconds: lapSeconds),
        Car("Computer", later + 7, laps, ahead: ahead, lapSeconds: lapSeconds),
    ];

    private static double? Seconds(TimeSpan? difference) => difference?.TotalSeconds;

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-29)]
    public void The_same_race_says_how_far_the_clocks_are_apart(double ahead)
    {
        Seconds(SessionJoin.ClockDifference(SeenBy("Anna", ahead), SeenBy("Bo"))).ShouldBe(ahead);
        Seconds(SessionJoin.ClockDifference(SeenBy("Bo"), SeenBy("Anna", ahead))).ShouldBe(-ahead);
    }

    [Fact]
    public void A_clock_that_is_too_far_off_is_not_believed() =>
        SessionJoin.ClockDifference(SeenBy("Anna", 31), SeenBy("Bo")).ShouldBeNull();

    [Fact]
    public void One_lap_of_a_small_field_is_not_enough()
    {
        SessionJoin.ClockDifference(SeenBy("Anna", laps: 1)[..2], SeenBy("Bo", laps: 1)[..2]).ShouldBeNull();
        SessionJoin.ClockDifference(SeenBy("Anna", laps: 1), SeenBy("Bo", laps: 1)).ShouldNotBeNull();
    }

    /// <summary>On a short track the next race is only a minute later, and the clocks take some of that away.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(-15)]
    public void The_same_people_in_a_race_that_was_started_again_are_not_in_the_first(double ahead) =>
        SessionJoin.ClockDifference(SeenBy("Anna", ahead, later: 48, lapSeconds: 45), SeenBy("Bo", lapSeconds: 45)).ShouldBeNull();

    /// <summary>Both race the same computer drivers, who drive the same every time.</summary>
    [Fact]
    public void Two_who_do_not_see_each_other_are_not_in_the_same_race()
    {
        var anna = SeenBy("Anna").Where(car => car.Entry.DisplayName != "Bo").ToList();
        var bo = SeenBy("Bo").Where(car => car.Entry.DisplayName != "Anna").ToList();

        SessionJoin.ClockDifference(anna, bo).ShouldBeNull();
        SessionJoin.ClockDifference(SeenBy("Anna"), bo).ShouldBeNull("only one of them sees the other");
    }

    [Fact]
    public void Two_servers_with_other_people_are_two_races() =>
        SessionJoin.ClockDifference(
            [Car("Anna", 0, records: true), Car("Bo", 3)],
            [Car("Carl", 0, records: true), Car("Dora", 3)]).ShouldBeNull();

    [Fact]
    public void Laps_that_do_not_agree_are_not_the_same_race() =>
        SessionJoin.ClockDifference(
            SeenBy("Anna"),
            [Car("Anna", 4), Car("Bo", 12, records: true), Car("Computer", -9)]).ShouldBeNull();

    /// <summary>Two cars with the same name, number and make are compared in every way, and only one way agrees.</summary>
    [Fact]
    public void Two_who_look_the_same_do_not_stop_the_others()
    {
        TimedCar[] twins = [Car("Twin", 11), Car("Twin", 19)];

        SessionJoin.ClockDifference([.. SeenBy("Anna", 2), .. twins.Select(twin => Later(twin, 2))], [.. SeenBy("Bo"), .. twins])
            .ShouldNotBeNull().TotalSeconds.ShouldBe(2);
        SessionJoin.FindSame(twins[1], twins).ShouldBe(twins[1]);
    }

    [Fact]
    public void Somebody_who_begins_again_is_another_car()
    {
        var before = Car("Anna", 0, laps: 5);
        var again = Car("Anna", 700, laps: 2);

        SessionJoin.FindSame(again, [before]).ShouldBeNull();
        // Before the first lap is done nothing can be compared but the number of them.
        SessionJoin.FindSame(Car("Anna", 700, laps: 0), [before]).ShouldBeNull();
        SessionJoin.FindSame(Car("Anna", 700.4, laps: 1), [before, again]).ShouldBe(again);
    }

    [Fact]
    public void Somebody_who_comes_back_in_a_race_that_goes_on_is_the_same_car()
    {
        var before = Car("Anna", 0, laps: 5);

        SessionJoin.FindSame(Car("Anna", 0, laps: 3, from: 6), [before]).ShouldBe(before);
        SessionJoin.FindSame(Car("Bo", 0), [before]).ShouldBeNull();
    }

    [Fact]
    public void What_two_know_of_a_car_is_put_together()
    {
        var first = new SessionEntry
        {
            EntryNumber = 4, DisplayName = "Anna", FirstSeenAtUtc = Noon, LastSeenAtUtc = Noon.AddMinutes(5), Position = 3, GridPosition = 9,
            CompletedLaps = 4,
        };
        var second = new SessionEntry
        {
            EntryNumber = 8, DisplayName = "Anna", FirstSeenAtUtc = Noon.AddMinutes(2), LastSeenAtUtc = Noon.AddMinutes(9), Position = 1,
            CompletedLaps = 7, EarlierBestLapTimeMs = 90_000, FinishStatus = DriverFinishStatus.Finished,
        };
        var both = first with
        {
            LastSeenAtUtc = Noon.AddMinutes(9), Position = 1, CompletedLaps = 7, FinishStatus = DriverFinishStatus.Finished,
        };

        SessionJoin.Merge(first, second).ShouldBeEquivalentTo(both);
        SessionJoin.Merge(second, first).ShouldBeEquivalentTo(both with { EntryNumber = 8 });
    }

    private static TimedCar Later(TimedCar car, double seconds) =>
        car with { Laps = [.. car.Laps.Select(lap => lap with { CrossedAtUtc = lap.CrossedAtUtc?.AddSeconds(seconds) })] };
}
