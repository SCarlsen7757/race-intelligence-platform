using System.Security.Cryptography;
using System.Text;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

public sealed class SessionJoinTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private const double LapSeconds = 90;

    /// <summary>The id of whoever has this name here.</summary>
    private static Guid IdOf(string name) => new(MD5.HashData(Encoding.UTF8.GetBytes(name)));

    /// <summary>A car that crosses the line for the first time after a lap, and so many seconds after the leader.</summary>
    /// <param name="ahead">How far the clock of whoever sees it is ahead, in seconds.</param>
    private static TimedCar Car(string name, double behind, int laps = 5, int from = 1, double ahead = 0, bool records = false, double lapSeconds = LapSeconds)
    {
        DateTimeOffset At(double lap) => Noon.AddSeconds(lap * lapSeconds + behind + ahead);
        return new(
            new SessionEntry
            {
                EntryNumber = 0,
                DriverId = IdOf(name),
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

    /// <summary>The computer that uploads first must not decide whether they are joined, or by how much.</summary>
    [Fact]
    public void It_does_not_matter_who_is_compared_with_whom()
    {
        // Only one of them knows how long a lap takes, and so that this is too much for the clocks.
        var anna = SeenBy("Anna", 24, lapSeconds: 45);
        var bo = SeenBy("Bo", lapSeconds: 45).Select(car => car with { Laps = [.. car.Laps.Select(lap => lap with { LapTimeMs = null })] }).ToList();
        SessionJoin.ClockDifference(anna, bo).ShouldBeNull();
        SessionJoin.ClockDifference(bo, anna).ShouldBeNull();

        TimedCar[] uneven = [Car("Anna", 4.8, laps: 1, records: true), Car("Bo", 7.9, laps: 1), Car("Computer", 12.1, laps: 1), Car("Dora", 5.2, laps: 1)];
        TimedCar[] even = [Car("Anna", 0, laps: 1), Car("Bo", 3, laps: 1, records: true), Car("Computer", 7, laps: 1), Car("Dora", 0, laps: 1)];
        Seconds(SessionJoin.ClockDifference(uneven, even)).ShouldNotBeNull().ShouldBe(5, 0.001);
        Seconds(SessionJoin.ClockDifference(even, uneven)).ShouldNotBeNull().ShouldBe(-5, 0.001);

        // More than two seconds from the first to the last, so two groups have the same number.
        TimedCar[] wide = [Car("Anna", 0, laps: 1, records: true), Car("Bo", 4, laps: 1), Car("Computer", 9, laps: 1), Car("Dora", 3, laps: 1)];
        Seconds(SessionJoin.ClockDifference(wide, even)).ShouldBe(1.5);
        Seconds(SessionJoin.ClockDifference(even, wide)).ShouldBe(-1.5);
    }

    /// <summary>Both race the same computer drivers, who drive the same every time.</summary>
    [Fact]
    public void Two_who_do_not_see_each_other_are_not_in_the_same_race()
    {
        var anna = SeenBy("Anna").Where(car => car.Entry.DriverId != IdOf("Bo")).ToList();
        var bo = SeenBy("Bo").Where(car => car.Entry.DriverId != IdOf("Anna")).ToList();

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

    /// <summary>The two entries of somebody who has begun again are compared in every way, and only one way agrees.</summary>
    [Fact]
    public void Somebody_who_is_there_twice_does_not_stop_the_others()
    {
        TimedCar[] twins = [Car("Twin", 11), Car("Twin", 19)];

        SessionJoin.ClockDifference([.. SeenBy("Anna", 2), .. twins.Select(twin => Later(twin, 2))], [.. SeenBy("Bo"), .. twins])
            .ShouldNotBeNull().TotalSeconds.ShouldBe(2);
        SessionJoin.FindSame(twins[1], twins).ShouldBe(twins[1]);
        // One lap of each could be compared in four ways, and proves nothing.
        TimedCar[] few = [Car("Anna", 0, laps: 0, records: true), Car("Bo", 3, laps: 0, records: true), Car("Twin", 11, laps: 1), Car("Twin", 11.4, laps: 1)];
        SessionJoin.ClockDifference(few, few).ShouldBeNull();
    }

    /// <summary>The same cars, with something else about that of Anna.</summary>
    private static List<TimedCar> With(IEnumerable<TimedCar> cars, Func<SessionEntry, SessionEntry> anna) =>
        [.. cars.Select(car => car.Entry.DriverId == IdOf("Anna") ? car with { Entry = anna(car.Entry) } : car)];

    [Fact]
    public void A_name_says_nothing_about_who_it_is()
    {
        var seen = With(SeenBy("Anna", 2), anna => anna with { DisplayName = "Annika", CarNumber = 8 });

        Seconds(SessionJoin.ClockDifference(seen, SeenBy("Bo"))).ShouldBe(2);
        SessionJoin.FindSame(SeenBy("Anna", 2)[0], seen).ShouldBe(seen[0]);
    }

    /// <summary>Everything else is the same.</summary>
    [Fact]
    public void Somebody_with_another_id_or_in_another_car_is_another_entry()
    {
        var seen = SeenBy("Anna");
        foreach (var other in new[]
        {
            With(SeenBy("Bo"), anna => anna with { DriverId = Guid.CreateVersion7() }),
            With(SeenBy("Bo"), anna => anna with { SimCarId = "another car" }),
        })
        {
            SessionJoin.ClockDifference(seen, other).ShouldBeNull();
            SessionJoin.FindSame(seen[0], [other[0]]).ShouldBeNull();
            SessionJoin.Evidence(seen[0], [other[0]]).ShouldBe(default);
        }
    }

    /// <summary>The first recording began in the second lap after that, so nothing is the same in the one before it.</summary>
    [Fact]
    public void The_one_with_laps_that_agree_chooses_first()
    {
        var known = Car("Anna", 700, laps: 3, from: 2);
        TimedCar[] twice = [Car("Anna", 0, laps: 1), Car("Anna", 700, laps: 4)];

        SessionJoin.FindSame(twice[0], [known]).ShouldBe(known, "nothing says that it is not");
        twice.OrderByDescending(car => SessionJoin.Evidence(car, [known])).First().ShouldBe(twice[1]);
    }

    /// <summary>Whoever came after that has only seen the second one, and no lap has been driven since. The first one is marked.</summary>
    [Fact]
    public void Without_laps_the_one_from_after_beginning_again_chooses_first()
    {
        var known = Car("Anna", 100.3, laps: 0);
        var before = Car("Anna", 0, laps: 1);
        TimedCar[] twice =
        [
            before with { Laps = [], Entry = before.Entry with { StartedAgain = true, LastSeenAtUtc = known.Entry.LastSeenAtUtc?.AddSeconds(-1) } },
            Car("Anna", 100, laps: 0),
        ];

        SessionJoin.FindSame(twice[0], [known]).ShouldBe(known, "it could be a lap that was counted a moment later");
        twice.OrderByDescending(car => SessionJoin.Evidence(car, [known])).First().ShouldBe(twice[1]);
        SessionJoin.FindSame(known, twice).ShouldBe(twice[1]);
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
    public void Somebody_who_begins_again_after_one_lap_is_another_car()
    {
        var before = Car("Anna", 0, laps: 1);
        before = before with { Entry = before.Entry with { StartedAgain = true } };
        var again = Car("Anna", 100, laps: 0);
        var stillInTheFirstLap = Car("Anna", 100.3, laps: 0);

        SessionJoin.FindSame(stillInTheFirstLap, [before]).ShouldBeNull();
        SessionJoin.FindSame(stillInTheFirstLap, [before, again]).ShouldBe(again);
        // One collector counts the lap a moment later, and that is not beginning again.
        var late = before with { Laps = [], Entry = before.Entry with { CompletedLaps = 0, LastSeenAtUtc = before.Entry.LastSeenAtUtc?.AddSeconds(1) } };
        SessionJoin.FindSame(late, [before]).ShouldBe(before);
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
            EntryNumber = 4, FirstSeenAtUtc = Noon, LastSeenAtUtc = Noon.AddMinutes(5), Position = 3, GridPosition = 9,
            CompletedLaps = 4,
        };
        var second = new SessionEntry
        {
            EntryNumber = 8, FirstSeenAtUtc = Noon.AddMinutes(2), LastSeenAtUtc = Noon.AddMinutes(9), Position = 1,
            CompletedLaps = 7, EarlierBestLapTimeMs = 90_000, FinishStatus = DriverFinishStatus.Finished,
        };
        var both = first with
        {
            LastSeenAtUtc = Noon.AddMinutes(9),
            Position = 1,
            CompletedLaps = 7,
            FinishStatus = DriverFinishStatus.Finished,
        };

        SessionJoin.Merge(first, second).ShouldBeEquivalentTo(both);
        SessionJoin.Merge(second, first).ShouldBeEquivalentTo(both with { EntryNumber = 8 });
        SessionJoin.Merge(first with { FirstSeenAtUtc = null }, second).FirstSeenAtUtc.ShouldBe(second.FirstSeenAtUtc);
        SessionJoin.Merge(second, first with { FirstSeenAtUtc = null }).FirstSeenAtUtc.ShouldBe(second.FirstSeenAtUtc);
    }

    private static TimedCar Later(TimedCar car, double seconds) =>
        car with { Laps = [.. car.Laps.Select(lap => lap with { CrossedAtUtc = lap.CrossedAtUtc?.AddSeconds(seconds) })] };
}
