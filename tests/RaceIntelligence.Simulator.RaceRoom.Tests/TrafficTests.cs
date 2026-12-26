using Shouldly;
using static RaceIntelligence.Simulator.RaceRoom.Tests.Races;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

public sealed class TrafficTests
{
    [Theory]
    [InlineData("Hypercar=8,DPi=6,GTR3=7,DTM24=3,DTM25=3,DTM26=3", "Knutstorp", "Race", 1)]
    [InlineData("Hypercar=20,DPi=20,GTR3=20", "Brands Hatch", "Race", 2)]
    [InlineData("GTR3=30", "Monza", "Race", 3)]
    [InlineData("Hypercar=20,DPi=20,GTR3=20", "Knutstorp", "Qualify", 1000)]
    [InlineData("Hypercar=8,DPi=8,GTR3=14", "Brands Hatch", "Practice", 1)]
    public void No_two_cars_are_in_the_same_place(string cars, string track, string kind, int seed)
    {
        var options = new SimulationOptions { Cars = cars, Track = track, Seed = seed };
        var race = new Race(RacePlan.For(options, Enum.Parse<RaceRoomSession>(kind), 700));
        var length = race.Circuit.Length;
        while (!race.Over)
        {
            race.Advance();
            race.Time.ShouldBeLessThan(1100, "somebody never finishes");
            var road = race.Cars.Where(car => !car.InPitLane && car.Side > -5.2).OrderBy(car => car.Place).ToArray();
            for (var i = 0; i < road.Length; i++)
            {
                // More than two next to each other don't fit, so further ahead there is nobody.
                for (var ahead = 1; ahead <= Math.Min(3, road.Length - 1); ahead++)
                {
                    var (one, next) = (road[i], road[(i + ahead) % road.Length]);
                    var metres = ((next.Place - one.Place + 1) % 1) * length;
                    (metres < Traffic.CarLength && Math.Abs(one.Side - next.Side) < 1.9)
                        .ShouldBeFalse($"{one.Slot} and {next.Slot} after {race.Time:0.0} seconds");
                }
            }
        }
    }

    [Fact]
    public void Cars_pass_each_other_and_a_faster_class_gets_by()
    {
        var race = RaceOf("Hypercar=8,GTR3=20", 1200, 1);
        var passing = new RaceCar?[race.Cars.Count];
        var (among, by, blue) = (0, 0, 0);
        while (!race.Over)
        {
            race.Advance();
            foreach (var car in race.Cars)
            {
                if (car.Passes is { } other)
                {
                    (race.Time - car.PassBegan).ShouldBeLessThan(25, "every pass comes to an end");
                    other.PassedBy.ShouldBe(car);
                    if (passing[car.Slot] != other)
                    {
                        (among, by) = car.Class == other.Class ? (among + 1, by) : (among, by + 1);
                        blue += other.LetsBy ? 1 : 0;
                    }
                }

                passing[car.Slot] = car.Passes;
            }
        }

        among.ShouldBeInRange(5, 100);
        by.ShouldBeGreaterThan(100, "the Hypercars lap the GTR3s all the time");
        blue.ShouldBeGreaterThanOrEqualTo(by * 9 / 10);
    }

    [Theory]
    [InlineData("Hypercar=8,DPi=8,GTR3=14")]
    [InlineData("Hypercar=20,DPi=20,GTR3=20")]
    public void The_others_cost_time_but_not_much(string cars)
    {
        var race = Drive(RaceOf(cars, 900, 1));
        var alone = Drive(RaceOf("GTR3=1", 900, 1));
        race.Over.ShouldBeTrue();

        foreach (var car in race.Cars.Where(car => !car.Retired && car.Spins == 0))
        {
            // Together with the stops, which a lone car has too.
            var lap = car.FinishedAt!.Value / car.CompletedLaps;
            lap.ShouldBeInRange(car.Ideal.Seconds, car.Ideal.Seconds * 1.3, $"{car.Slot}, {car.Model.Name}");
        }

        alone.Cars[0].BestLap!.Value.ShouldBeLessThan(
            race.Cars.Where(car => car.Model == alone.Cars[0].Model).Min(car => car.BestLap!.Value) + TimeSpan.FromSeconds(1));
    }

    private static Race RaceOf(string cars, double seconds, int seed) => new(RacePlan.Random(seconds, FieldOf(cars), seed));
}
