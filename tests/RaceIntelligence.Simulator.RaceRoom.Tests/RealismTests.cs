using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

/// <summary>
/// The telemetry of a simulated driver beside that of a real one, in a GT3 car over eight laps of a race.
/// Only such summary numbers of the real race are here. It was on another track and with one driver, so the
/// limits are wide: they catch data that no person could have driven, not a small difference.
/// </summary>
public sealed class RealismTests
{
    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 9)]
    [InlineData(3, 14)]
    public void Eight_laps_look_like_eight_laps_of_a_person(int seed, int slot)
    {
        var laps = Drive(seed, slot);
        var throttle = laps.Select(sample => (double)sample.Throttle!).ToList();
        var brake = laps.Select(sample => (double)sample.Brake!).ToList();
        var steering = laps.Select(sample => (double)sample.Steering!).ToList();
        var travel = laps.Select(sample => sample.SuspensionTravelFl!.Value * 1000.0).ToList();
        var pull = laps.Zip(laps.Skip(1), (one, next) => (next.Speed - one.Speed) / (next.SimulationTime - one.SimulationTime)).Order().ToList();

        (string What, double Real, double From, double To, double Here)[] measures =
        [
            ("throttle all the way down", 0.63, 0.38, 0.75, Share(throttle, value => value > 0.98)),
            ("throttle up", 0.20, 0.12, 0.42, Share(throttle, value => value < 0.02)),
            ("throttle in between", 0.16, 0.06, 0.30, Share(throttle, value => value is >= 0.02 and <= 0.98)),
            ("throttle from sample to sample", 0.091, 0.045, 0.14, Spread(Changes(throttle))),
            ("brake up", 0.87, 0.70, 0.93, Share(brake, value => value < 0.02)),
            ("brake all the way down", 0.01, 0, 0.05, Share(brake, value => value > 0.98)),
            ("brake from sample to sample", 0.013, 0.008, 0.03, Spread(Changes(brake))),
            ("both pedals", 0.02, 0, 0.05, laps.Average(sample => sample is { Brake: > 0.05f, Throttle: > 0.05f } ? 1.0 : 0)),
            ("steering from sample to sample", 0.0036, 0.002, 0.007, Spread(Changes(steering))),
            ("suspension, average in mm", 28, 20, 36, travel.Average()),
            ("suspension, least", 4, 1, 12, travel.Min()),
            ("suspension, most", 75, 48, 90, travel.Max()),
            ("suspension from sample to sample", 0.72, 0.4, 1.0, Spread(Changes(travel))),
            ("hardest braking in m/s²", -15.3, -19, -11, pull[pull.Count / 100]),
            ("front left tyre in °C", 95, 70, 105, laps.Average(sample => sample.TyreTempFlMiddle!.Value)),
            ("front left brake in °C", 386, 280, 500, laps.Average(sample => sample.BrakeTempFl!.Value)),
        ];

        measures.Where(measure => measure.Here < measure.From || measure.Here > measure.To)
            .Select(measure => $"{measure.What}: {measure.Here:0.####}, really {measure.Real}, allowed {measure.From} to {measure.To}")
            .ShouldBeEmpty();
    }

    /// <summary>Whatever the driver does, the car obeys its tyres and its engine.</summary>
    [Theory]
    [InlineData("Hypercar=2")]
    [InlineData("DPi=2")]
    [InlineData("GTR3=2")]
    public void No_car_brakes_turns_or_pulls_harder_than_it_can(string cars)
    {
        Field.TryParse(cars, out var field, out _).ShouldBeTrue();
        var race = new Race(RacePlan.Random(300, field, 5));
        var before = race.Cars.Select(car => car.Speed).ToArray();
        while (!race.Over)
        {
            race.Advance();
            foreach (var car in race.Cars)
            {
                car.Suspension.ShouldBeInRange(0.5, 1);
                (car.PitLane is PitLaneState.Stopped && car.Speed > 0).ShouldBeFalse("it serves the car before it stands");
                var along = (car.Speed - before[car.Slot]) / Race.Step;
                var side = car.Speed * car.Speed * Circuit.Usual.PointAt(car.Distance).Curvature;
                var tyres = along + (along < 0 ? car.Model.Drag(before[car.Slot]) : 0);
                Math.Sqrt(tyres * tyres + side * side).ShouldBeLessThan(car.Model.TyreHold(before[car.Slot]) * 1.05 + 0.3, $"{car.Model.Name} at {car.Distance:0} m");
                along.ShouldBeLessThan(car.Model.EnginePull(before[car.Slot]) + 0.01);
                before[car.Slot] = car.Speed;
            }
        }
    }

    /// <summary>Eight laps on the track in a row, as RaceRoom would have sampled them.</summary>
    private static List<RaceRoomTelemetrySample> Drive(int seed, int slot)
    {
        var options = new SimulationOptions { Seed = seed, Minutes = 22, Cars = "GTR3=20", Track = "Brands Hatch" };
        var race = new Race(RacePlan.For(options, RaceRoomSession.Race, options.Minutes * 60));
        var view = new DriverView(options, race, slot, Guid.Empty, DateTimeOffset.UnixEpoch);
        var car = race.Cars[slot];
        var pits = car.PitStops[0].AfterLap;
        var samples = new List<RaceRoomTelemetrySample>();
        while (!race.Over)
        {
            race.Advance();
            view.Advance();
            while (view.NextSample() is { } reading)
            {
                var lap = reading.Sample.LapNumber;
                if (lap > 1 && lap != pits && lap != pits + 1)
                {
                    samples.Add(reading.Sample);
                }
            }
        }

        // Not a lap with a spin, which would hide everything else, and not the one after the finish.
        var steady = samples.GroupBy(sample => sample.LapNumber).Where(lap => lap.Key <= car.CompletedLaps && lap.Min(sample => sample.Speed) > 5).Take(8).ToList();
        steady.Count.ShouldBe(8);
        return [.. steady.SelectMany(lap => lap)];
    }

    private static double Share(IReadOnlyList<double> values, Func<double, bool> fits) => values.Average(value => fits(value) ? 1.0 : 0);

    private static List<double> Changes(IReadOnlyList<double> values) => [.. values.Zip(values.Skip(1), (one, next) => next - one)];

    private static double Spread(IReadOnlyList<double> values)
    {
        var mean = values.Average();
        return Math.Sqrt(values.Average(value => (value - mean) * (value - mean)));
    }
}
