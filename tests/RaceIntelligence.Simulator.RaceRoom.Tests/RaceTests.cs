using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

public sealed class RaceTests
{
    [Fact]
    public void Everyone_stops_once_and_finishes_in_order_except_the_one_who_retires()
    {
        var race = Drive(new Race(RacePlan.Demo(900, Usual)));

        race.Time.ShouldBeInRange(900, 900 + 2.5 * race.Cars[^1].Ideal.Seconds);
        var order = race.Order();
        order.Count(car => car.Retired).ShouldBe(1);
        order[^1].Retired.ShouldBeTrue();
        foreach (var car in order.SkipLast(1))
        {
            car.FinishedAt.ShouldNotBeNull();
            car.Stops.ShouldBe(1, car.Name);
            car.BestLap!.Value.TotalSeconds.ShouldBeInRange(car.Ideal.Seconds, car.Ideal.Seconds * 1.1);
        }

        order.SkipLast(1).Zip(order.Skip(1).SkipLast(1)).ShouldAllBe(pair =>
            pair.First.CompletedLaps > pair.Second.CompletedLaps ||
            (pair.First.CompletedLaps == pair.Second.CompletedLaps && pair.First.FinishedAt <= pair.Second.FinishedAt));
        // Lapped cars, because the slower class has to be handled too.
        order[0].CompletedLaps.ShouldBeGreaterThan(order[^2].CompletedLaps);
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

    [Fact]
    public void Each_sector_turns_yellow_only_for_a_car_that_stands_in_it_and_clears_again()
    {
        var race = new Race(RacePlan.Demo(600, Usual));
        var yellow = 0.0;
        while (!race.Over)
        {
            race.Advance();
            var standing = race.Cars.Where(car => car.StandsUntil > race.Time && !car.Retired).Select(car => car.Sector - 1).ToHashSet();
            for (var sector = 0; sector < 3; sector++)
            {
                if (standing.Contains(sector))
                {
                    race.Yellow[sector].ShouldBeTrue();
                }

                yellow += race.Yellow[sector] ? Race.Step : 0;
            }
        }

        // Three cars stand for 6, 4 and 14 seconds, and each yellow lasts a little longer.
        yellow.ShouldBeInRange(24, 38);
        race.Yellow.ShouldAllBe(shown => !shown);
    }

    [Fact]
    public void Splits_add_up_to_the_lap_and_laps_to_the_race()
    {
        var race = new Race(RacePlan.Demo(300, Usual));
        var car = race.Cars[0];
        var total = 0.0;
        for (var laps = 0; !race.Over;)
        {
            race.Advance();
            if (car.CompletedLaps > laps)
            {
                laps++;
                total += car.PreviousLap!.Value.TotalSeconds;
                car.PreviousSplits[2].ShouldBe(car.PreviousLap);
                car.PreviousSplits[0]!.Value.ShouldBeLessThan(car.PreviousSplits[1]!.Value);
                car.PreviousSplits[1]!.Value.ShouldBeLessThan(car.PreviousSplits[2]!.Value);
            }
        }

        total.ShouldBe(car.FinishedAt!.Value, 0.001);
    }

    /// <summary>A chart of a channel that is never there would be tested by nobody.</summary>
    [Fact]
    public void Every_channel_is_reported_by_some_car_and_always_a_number()
    {
        var one = ChannelsOf("Hypercar=1");
        var two = ChannelsOf("LMP2=1");
        var three = ChannelsOf("LMGT3=1");

        one.ShouldContain("BatteryStateOfChargePercent");
        one.ShouldNotContain("AbsActive");
        two.ShouldNotContain("BatteryStateOfChargePercent");
        three.ShouldContain("AbsActive");
        one.Union(two).Union(three).Count().ShouldBe(typeof(RaceRoomTelemetrySample).GetProperties().Length);
    }

    private static HashSet<string> ChannelsOf(string cars)
    {
        var race = new Race(RacePlan.Demo(300, FieldOf(cars)));
        var telemetry = new CarTelemetry(race, race.Cars[0]);
        var channels = typeof(RaceRoomTelemetrySample).GetProperties();
        HashSet<string>? reported = null;
        for (var step = 0; !race.Over; step++)
        {
            race.Advance();
            telemetry.Advance();
            if (step % 20 == 0)
            {
                var sample = telemetry.ToSample(Guid.Empty, DateTimeOffset.UnixEpoch, race.Time);
                foreach (var channel in channels)
                {
                    var value = channel.GetValue(sample);
                    (value is float or double && !double.IsFinite(Convert.ToDouble(value))).ShouldBeFalse(channel.Name);
                }

                var there = channels.Where(channel => channel.GetValue(sample) is not null).Select(channel => channel.Name).ToHashSet();
                (reported ??= there).SetEquals(there).ShouldBeTrue("a car reports the same channels all the time");
                new[] { sample.RideHeightFl, sample.RideHeightFr, sample.RideHeightRl, sample.RideHeightRr }.ShouldAllBe(height => height > 0);
                sample.EngineRpm.ShouldBeLessThan((float)(race.Cars[0].Model.MaxRpm * 1.02));
            }
        }

        return reported!;
    }

    [Fact]
    public void A_faster_class_is_faster_and_all_cars_of_a_class_are_close()
    {
        var laps = CarClass.All.Select(one => one.Models.Select(model => Circuit.Instance.IdealLapOf(model).Seconds).ToList()).ToList();

        (laps[1].Min() / laps[0].Max()).ShouldBeInRange(1.01, 1.06);
        (laps[2].Min() / laps[1].Max()).ShouldBeInRange(1.05, 1.15);
        laps.ShouldAllBe(one => one.Max() / one.Min() < 1.01);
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

    [Fact]
    public void The_position_on_the_map_moves_as_fast_as_the_car()
    {
        var race = new Race(RacePlan.Demo(200, Usual));
        var telemetry = new CarTelemetry(race, race.Cars[0]);
        RaceRoomTelemetrySample? last = null;
        var metres = 0.0;
        var driven = 0.0;
        while (!race.Over)
        {
            race.Advance();
            telemetry.Advance();
            var sample = telemetry.ToSample(Guid.Empty, DateTimeOffset.UnixEpoch, race.Time);
            if (last is not null)
            {
                metres += Math.Sqrt(Math.Pow(sample.WorldPositionX!.Value - last.WorldPositionX!.Value, 2)
                    + Math.Pow(sample.WorldPositionZ!.Value - last.WorldPositionZ!.Value, 2));
                driven += sample.Speed * Race.Step;
            }

            last = sample;
        }

        metres.ShouldBe(driven, driven * 0.005);
    }

    [Fact]
    public void Tyres_wear_and_fuel_burns_until_the_stop()
    {
        var race = new Race(RacePlan.Demo(600, Usual));
        var car = race.Cars[11];
        var telemetry = new CarTelemetry(race, car);
        var laps = new Dictionary<int, RaceRoomTelemetrySample>();
        while (!race.Over)
        {
            race.Advance();
            telemetry.Advance();
            laps.TryAdd(car.CompletedLaps, telemetry.ToSample(Guid.Empty, DateTimeOffset.UnixEpoch, race.Time));
        }

        var before = laps[car.StopAfterLap];
        var after = laps[car.StopAfterLap + 1];
        before.TyreWearFl!.Value.ShouldBeGreaterThan(laps[1].TyreWearFl!.Value);
        before.FuelLeft.ShouldBeLessThan(laps[1].FuelLeft);
        after.TyreWearFl!.Value.ShouldBeLessThan(before.TyreWearFl!.Value);
        after.FuelLeft.ShouldBeGreaterThan(before.FuelLeft);
        laps.Values.ShouldAllBe(sample => sample.FuelLeft > 0);
        laps.Values.ShouldContain(sample => sample.PitWindowStatus == (short)PitWindowStatus.Open);
    }

    [Fact]
    public void Another_seed_is_another_race_and_every_one_ends()
    {
        var races = Enumerable.Range(1, 12).Select(seed => Drive(new Race(RacePlan.Random(300, Usual, seed)))).ToList();

        races.ShouldAllBe(race => race.Over);
        races.Select(race => string.Join(',', race.Order().Select(car => car.Slot))).Distinct().Count().ShouldBe(12);
        var cars = races.SelectMany(race => race.Cars).ToList();
        cars.ShouldContain(car => car.Retired);
        cars.ShouldContain(car => car.StandsUntil != null && !car.Retired);
        cars.ShouldContain(car => car.Penalties > 0);
        cars.ShouldContain(car => !car.PreviousLapCounts && !car.Retired);
        races.ShouldAllBe(race => race.Cars.Count(car => car.Retired) < 8);
    }

    [Fact]
    public void The_leader_ends_the_race_also_while_its_connection_is_lost()
    {
        var plan = RacePlan.Demo(120, Usual) with { Incidents = [] };
        var winner = Drive(new Race(plan)).Order()[0];
        var race = Drive(new Race(plan with { Incidents = [new Incident(winner.Slot, IncidentKind.LostConnection, 0, 1000)] }));

        race.Cars[winner.Slot].FinishedAt.ShouldBe(winner.FinishedAt);
        race.Cars.Min(car => car.FinishedAt).ShouldBe(winner.FinishedAt);
        race.Order().ShouldNotContain(race.Cars[winner.Slot]);
    }

    [Fact]
    public void A_car_that_retires_does_not_go_on_after_a_later_spin()
    {
        var plan = RacePlan.Demo(300, Usual) with
        {
            Incidents = [new Incident(3, IncidentKind.Retirement, 100, 14), new Incident(3, IncidentKind.Spin, 105, 5)],
        };
        var race = Drive(new Race(plan));

        race.Cars[3].Retired.ShouldBeTrue();
        race.Cars[3].FinishedAt.ShouldBeNull();
    }

    [Fact]
    public void A_race_ends_when_nobody_is_left_in_it()
    {
        var race = Drive(new Race(RacePlan.Demo(300, FieldOf("LMGT3=1")) with { Incidents = [new Incident(0, IncidentKind.Retirement, 60, 14)] }));

        race.Over.ShouldBeTrue();
        race.Time.ShouldBeLessThan(80);
    }

    [Fact]
    public void Nobody_has_more_fuel_than_fits_in_the_car()
    {
        var race = new Race(RacePlan.Demo(14400, FieldOf("Hypercar=1")));
        var sample = new CarTelemetry(race, race.Cars[0]).ToSample(Guid.Empty, DateTimeOffset.UnixEpoch, 0);

        sample.FuelLeft.ShouldBe(90);
        sample.VirtualEnergyLeftMj!.Value.ShouldBeLessThanOrEqualTo(sample.VirtualEnergyCapacityMj!.Value);
    }

    [Fact]
    public void A_place_is_left_when_the_car_goes_on_and_those_before_it_were_passed_earlier()
    {
        var passings = new Passings();
        for (var time = 0; time <= 5; time++)
        {
            passings.Add(time * 5, time);
        }

        passings.Add(25, 10);
        passings.Add(25, 15);
        passings.At(24).ShouldBe(4.8, 1e-9);
        passings.At(25).ShouldBe(5, "it came then, and still stands there");
        passings.Add(30, 16);
        passings.At(24).ShouldBe(4.8, 1e-9);
        passings.At(25).ShouldBe(15);
        passings.At(28).ShouldBe(15.6, 1e-9);
        passings.At(-3).ShouldBe(0);
    }

    [Fact]
    public void The_same_seed_is_the_same_race()
    {
        var one = Drive(new Race(RacePlan.Random(300, Usual, 7)));
        var two = Drive(new Race(RacePlan.Random(300, Usual, 7)));

        one.Cars.Select(car => (car.Distance, car.BestLap, car.FinishedAt, car.Retired))
            .ShouldBe(two.Cars.Select(car => (car.Distance, car.BestLap, car.FinishedAt, car.Retired)));
    }

    [Fact]
    public void A_gap_is_the_time_since_the_car_ahead_was_there()
    {
        var race = new Race(RacePlan.Demo(300, Usual));
        var places = new List<(double[] Distances, double Time)>();
        while (race.Time < 60)
        {
            race.Advance();
            places.Add(([.. race.Cars.Select(car => car.Distance)], race.Time));
        }

        var order = race.Order();
        foreach (var (ahead, behind) in order.Zip(order.Skip(1)))
        {
            var there = places.First(moment => moment.Distances[ahead.Slot] >= behind.Distance).Time;
            race.Gap(ahead, behind).TotalSeconds.ShouldBe(race.Time - there, 0.03, $"{behind.Name} behind {ahead.Name}");
        }

        Drive(race);
        order = race.Order();
        order[1].CompletedLaps.ShouldBe(order[0].CompletedLaps);
        race.Gap(order[0], order[1]).TotalSeconds.ShouldBe(order[1].FinishedAt!.Value - order[0].FinishedAt!.Value, 0.03);
    }

    private static IReadOnlyList<FieldCar> Usual { get; } = FieldOf(Field.Usual);

    private static IReadOnlyList<FieldCar> FieldOf(string text) =>
        Field.TryParse(text, out var cars, out var error) ? cars : throw new InvalidOperationException(error);

    private static Race Drive(Race race)
    {
        while (!race.Over && race.Time < race.Seconds + 600)
        {
            race.Advance();
        }

        return race;
    }
}
