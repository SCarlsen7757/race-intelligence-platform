using System.ComponentModel.DataAnnotations;
using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

public sealed class WeekendTests
{
    [Fact]
    public void Classes_that_are_as_fast_as_each_other_are_mixed_on_the_grid()
    {
        var plan = RacePlan.Random(600, Races.Usual, 1);
        var grid = plan.Entries.OrderBy(entry => entry.GridPlace).Select(entry => entry.Car.Class).ToList();

        grid.Select(one => one.Level).ShouldBeInOrder();
        // Class after class there would be as many blocks as there are classes.
        grid.Zip(grid.Skip(1)).Count(pair => pair.First != pair.Second).ShouldBeGreaterThan(CarClass.All.Count);
    }

    [Fact]
    public void The_race_starts_in_the_order_of_the_qualifying()
    {
        var weekend = new Weekend(new SimulationOptions { Minutes = 10, Seed = 3, Session = SessionChoice.Weekend });
        var kinds = new List<RaceRoomSession>();
        List<int> qualified = [];
        while (weekend.Next())
        {
            kinds.Add(weekend.Race.Kind);
            if (weekend.Race.Kind is RaceRoomSession.Race)
            {
                weekend.Race.Order().Select(car => car.Slot).ShouldBe(qualified);
                break;
            }

            while (weekend.Advance())
            {
            }

            qualified = [.. weekend.Race.Order().Select(car => car.Slot)];
            weekend.Race.Cars.Count(car => car.BestLap is not null).ShouldBeGreaterThan(20);
        }

        kinds.ShouldBe([RaceRoomSession.Practice, RaceRoomSession.Qualify, RaceRoomSession.Race]);
    }

    [Theory]
    [InlineData("Knutstorp", "Practice")]
    [InlineData("Brands Hatch", "Qualify")]
    [InlineData("Monza", "Practice")]
    [InlineData("Monza", "Qualify")]
    public void Without_a_race_the_fastest_lap_decides(string track, string session)
    {
        var weekend = new Weekend(new SimulationOptions { Minutes = 10, Seed = 1, Session = Enum.Parse<SessionChoice>(session), Track = track });
        weekend.Next().ShouldBeTrue();
        var race = weekend.Race;
        race.Cars.ShouldAllBe(car => car.PitLane == PitLaneState.Stopped, "everybody starts in the box");
        race.Cars.Select(car => car.Distance).Distinct().Count().ShouldBe(race.Cars.Count, "everybody has a box");
        while (weekend.Advance())
        {
            race.Time.ShouldBeLessThan(600 + 400, "somebody never comes back");
            race.Cars.ShouldAllBe(car => car.PitLane != PitLaneState.Stopped || !car.LapCounts, "no lap counts in the box");
            foreach (var car in race.Cars.Where(car => car.PreviousLapCounts && car.CompletedLaps > 0))
            {
                car.PreviousLap!.Value.TotalSeconds.ShouldBeInRange(car.Ideal.Seconds, car.Ideal.Seconds * 1.5);
            }
        }

        var order = race.Order();
        order.Where(car => car.BestLap is not null).Select(car => car.BestLap!.Value).ShouldBeInOrder();
        order.Count(car => car.BestLap is not null).ShouldBeGreaterThan(25);
        order.SkipWhile(car => car.BestLap is not null).ShouldAllBe(car => car.BestLap == null);
        race.Gap(order[0], order[1]).ShouldBeNull("they don't race");
        race.PitWindowOf(order[0]).Status.ShouldBe(PitWindowStatus.Unavailable);
        race.Cars.ShouldAllBe(car => car.LapStartedAt == 0 || car.LapStartedAt == car.FinishedAt || car.LapStartedAt < 600, "no lap begins after the time");
        race.Cars.ShouldContain(car => car.StopsMade > 0);
        race.Cars.ShouldAllBe(car => car.Fuel > 0);
    }

    [Theory]
    [InlineData("Knutstorp", "Knutstorp Ring", "GP", 2070)]
    [InlineData("Brands Hatch", "Brands Hatch Grand Prix", "Grand Prix", 3910)]
    [InlineData("Monza", "Autodromo di Monza", "Grand Prix", 5790)]
    public void A_track_has_the_name_and_about_the_length_of_the_real_one(string name, string track, string layout, double length)
    {
        var circuit = Circuit.All.Single(one => one.Name == name);

        (circuit.TrackName, circuit.LayoutName).ShouldBe((track, layout));
        circuit.Length.ShouldBe(length, tolerance: length * 0.02);
    }

    [Fact]
    public void Every_track_can_be_driven_and_the_classes_keep_their_order()
    {
        Circuit.All.Select(circuit => circuit.Length).ShouldBeInOrder();
        foreach (var circuit in Circuit.All)
        {
            var laps = Races.LapsByLevel(circuit);
            laps.Count.ShouldBe(3);
            foreach (var (faster, slower) in laps.Zip(laps.Skip(1)))
            {
                faster.Max().ShouldBeLessThan(slower.Min(), circuit.Name);
            }

            // Nothing but gentle turns would leave no corner to brake for.
            circuit.IdealLapOf(CarClass.All[0].Models[0]).Apexes.Count.ShouldBeGreaterThan(5, circuit.Name);
            // The end of the lap fits its beginning.
            var (last, first) = (circuit.PointAt(circuit.Length - 0.5), circuit.PointAt(0.5));
            Math.Sqrt(Math.Pow(last.X - first.X, 2) + Math.Pow(last.Z - first.Z, 2)).ShouldBe(1, 0.1);
        }
    }

    /// <summary>Otherwise two who start at different times could be in different ones.</summary>
    [Fact]
    public void A_weekend_is_over_before_the_next_one_begins_and_not_long_before()
    {
        var endless = new SimulationOptions { Seed = 7, Minutes = 6, Session = SessionChoice.Endless };
        var (number, began, _) = endless.Now(new DateTimeOffset(2027, 5, 1, 0, 0, 0, TimeSpan.Zero));
        for (var count = 0; count < 3; count++)
        {
            var next = began;
            while (endless.Now(next).Number == number)
            {
                next = next.AddSeconds(1);
            }

            var weekend = new Weekend(endless.Number(number));
            while (weekend.Next())
            {
                while (weekend.Advance())
                {
                }
            }

            ((next - began).TotalSeconds - weekend.Time).ShouldBeInRange(0, 180);
            (number, began, _) = endless.Now(next);
            began.ShouldBe(next, TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public void A_track_that_is_not_there_says_which_there_are() =>
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--track", "Spa"])).Message.ShouldContain("Knutstorp, Brands Hatch, Monza");
}
