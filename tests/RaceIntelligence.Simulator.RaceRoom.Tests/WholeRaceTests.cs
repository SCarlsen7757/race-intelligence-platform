using Shouldly;
using static RaceIntelligence.Simulator.RaceRoom.Tests.Races;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

/// <summary>Races with many cars from start to finish. Apart from the others, because they take the longest.</summary>
public sealed class WholeRaceTests
{
    [Fact]
    public void Another_seed_is_another_race_and_every_one_ends()
    {
        var races = Enumerable.Range(1, 8).Select(seed => Drive(new Race(RacePlan.Random(300, Usual, seed)))).ToList();

        races.ShouldAllBe(race => race.Over);
        races.Select(race => string.Join(',', race.Order().Select(car => car.Slot))).Distinct().Count().ShouldBe(8);
        var cars = races.SelectMany(race => race.Cars).ToList();
        cars.ShouldContain(car => car.Retired);
        cars.ShouldContain(car => car.StandsUntil != null && !car.Retired);
        cars.ShouldContain(car => car.Penalties > 0);
        cars.ShouldContain(car => !car.PreviousLapCounts && !car.Retired);
        races.ShouldAllBe(race => race.Cars.Count(car => car.Retired) < 8);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    [InlineData(3600)]
    public void A_short_and_a_long_race_both_end(double seconds)
    {
        var race = Drive(new Race(RacePlan.Demo(seconds, Usual)));

        race.Over.ShouldBeTrue();
        race.Cars.Where(car => !car.Retired).ShouldAllBe(car => car.CompletedLaps >= 1 && car.Stops <= 1);
    }

    /// <summary>Two drivers report the same race, and each takes samples at its own times.</summary>
    [Fact]
    public void Looking_at_the_race_does_not_change_it()
    {
        for (var seed = 1; seed <= 2; seed++)
        {
            var plan = RacePlan.Random(90, FieldOf("LMP2=60"), seed);
            var seen = new Race(plan);
            while (!seen.Over)
            {
                seen.Advance();
                seen.Order();
            }

            seen.Cars.Select(car => (car.Distance, car.FinishedAt)).ShouldBe(Drive(new Race(plan)).Cars.Select(car => (car.Distance, car.FinishedAt)));
        }
    }

    /// <summary>The feet decide what is burnt, and the strategy was made before the race.</summary>
    [Fact]
    public void Nobody_runs_dry_or_carries_much_too_much()
    {
        var race = new Race(RacePlan.Random(1800, FieldOf("Hypercar=9,LMP2=9,LMGT3=9"), 1));
        var burnt = new double[race.Cars.Count];
        while (!race.Over)
        {
            race.Advance();
            foreach (var car in race.Cars)
            {
                burnt[car.Slot] += car.Burnt;
                car.Fuel.ShouldBeGreaterThan(0, car.Model.Name);
            }
        }

        // Behind somebody else they use less.
        foreach (var car in race.Cars)
        {
            (burnt[car.Slot] / (car.Distance / Circuit.Instance.Length) / car.Ideal.LitresPerLap).ShouldBeInRange(0.75, 1, car.Model.Name);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Everybody_comes_out_of_the_pits_again(int seed)
    {
        var race = new Race(RacePlan.Random(1200, FieldOf("LMGT3=30"), seed));
        while (!race.Over && race.Time < 1500)
        {
            race.Advance();
        }

        race.Over.ShouldBeTrue();
        race.Cars.Where(car => !car.Retired).ShouldAllBe(car => car.Stops == car.PitStops.Count(stop => stop.AfterLap < car.CompletedLaps));
    }

    [Theory]
    [InlineData("LMGT3=1")]
    [InlineData("hypercar = 3, lmgt3 = 5")]
    [InlineData("Hypercar=20,LMP2=20,LMGT3=20")]
    [InlineData("LMP2=60")]
    public void A_race_of_any_field_ends_with_everyone_in_the_right_order(string cars)
    {
        var field = FieldOf(cars);
        foreach (var plan in (RacePlan[])[RacePlan.Demo(200, field), RacePlan.Random(200, field, 3)])
        {
            var race = Drive(new Race(plan));

            race.Over.ShouldBeTrue();
            race.Cars.Select(car => car.Name).ShouldBeUnique();
            race.Order(race.Cars[0]).Count.ShouldBe(field.Count);
            race.Cars.GroupBy(car => car.Class).Select(one => one.Min(car => car.BestLap ?? TimeSpan.MaxValue)).ShouldBeInOrder();
        }
    }

    [Theory]
    [InlineData("LMGT3=1")]
    [InlineData("LMGT3=4")]
    public void A_race_of_one_lap_has_no_stops(string cars)
    {
        var race = Drive(new Race(RacePlan.Random(60, FieldOf(cars), 1)));

        race.Cars.ShouldAllBe(car => car.PitStops.Count == 0 && !car.InPitLane);
    }
}
