using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

public sealed class RaceTests
{
    [Fact]
    public void Everyone_stops_once_and_finishes_in_order_except_the_one_who_retires()
    {
        var race = Drive(new Race(900));

        race.Time.ShouldBeInRange(900, 900 + 2.5 * Circuit.Instance.LapTime);
        var order = race.Order();
        order.Count(car => car.Retired).ShouldBe(1);
        order[^1].Retired.ShouldBeTrue();
        foreach (var car in order.SkipLast(1))
        {
            car.FinishedAt.ShouldNotBeNull();
            car.Stops.ShouldBe(1, car.Name);
            car.BestLap!.Value.TotalSeconds.ShouldBeInRange(Circuit.Instance.LapTime, Circuit.Instance.LapTime * 1.2);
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
        var race = Drive(new Race(seconds));

        race.Over.ShouldBeTrue();
        race.Cars.Where(car => !car.Retired).ShouldAllBe(car => car.CompletedLaps >= 1 && car.Stops <= 1);
    }

    [Fact]
    public void Each_sector_turns_yellow_only_for_a_car_that_stands_in_it_and_clears_again()
    {
        var race = new Race(600);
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
        var race = new Race(300);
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
    public void Every_channel_always_has_a_value_that_is_a_number()
    {
        var race = new Race(300);
        var telemetry = new CarTelemetry(race, race.Cars[Race.SimulatedSlot], Guid.CreateVersion7());
        var channels = typeof(RaceRoomTelemetrySample).GetProperties();
        for (var step = 0; !race.Over; step++)
        {
            race.Advance();
            telemetry.Advance();
            if (step % 20 == 0)
            {
                var sample = telemetry.ToSample(DateTimeOffset.UnixEpoch, race.Time);
                foreach (var channel in channels)
                {
                    var value = channel.GetValue(sample);
                    value.ShouldNotBeNull(channel.Name);
                    (value is float or double && !double.IsFinite(Convert.ToDouble(value))).ShouldBeFalse(channel.Name);
                }
            }
        }
    }

    [Fact]
    public void The_position_on_the_map_moves_as_fast_as_the_car()
    {
        var race = new Race(200);
        var telemetry = new CarTelemetry(race, race.Cars[0], Guid.CreateVersion7());
        RaceRoomTelemetrySample? last = null;
        var metres = 0.0;
        var driven = 0.0;
        while (!race.Over)
        {
            race.Advance();
            telemetry.Advance();
            var sample = telemetry.ToSample(DateTimeOffset.UnixEpoch, race.Time);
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
        var race = new Race(600);
        var car = race.Cars[Race.SimulatedSlot];
        var telemetry = new CarTelemetry(race, car, Guid.CreateVersion7());
        var laps = new Dictionary<int, RaceRoomTelemetrySample>();
        while (!race.Over)
        {
            race.Advance();
            telemetry.Advance();
            laps.TryAdd(car.CompletedLaps, telemetry.ToSample(DateTimeOffset.UnixEpoch, race.Time));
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

    private static Race Drive(Race race)
    {
        while (!race.Over && race.Time < race.Seconds + 600)
        {
            race.Advance();
        }

        return race;
    }
}
