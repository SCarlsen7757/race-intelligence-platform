using System.ComponentModel.DataAnnotations;
using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

public sealed class WeekendTests
{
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
                return;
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
    [InlineData("Circuit", "Practice")]
    [InlineData("Valley", "Qualify")]
    [InlineData("Forest", "Practice")]
    [InlineData("Forest", "Qualify")]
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

    [Fact]
    public void Every_track_can_be_driven_and_the_classes_keep_their_order()
    {
        Circuit.All.Select(circuit => circuit.Length).ShouldBeInOrder();
        foreach (var circuit in Circuit.All)
        {
            circuit.TrackName.ShouldStartWith("Simulated ");
            var laps = CarClass.All.Select(one => one.Models.Select(model => circuit.IdealLapOf(model).Seconds).ToList()).ToList();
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

    [Fact]
    public void A_track_that_is_not_there_says_which_there_are() =>
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--track", "Spa"])).Message.ShouldContain("Circuit, Valley, Forest");
}
