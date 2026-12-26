using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Simulator.RaceRoom.Tests;

public sealed class SimulatedRaceSourceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task A_race_is_reported_from_start_to_end_and_just_as_detailed_when_it_is_sped_up(double speed)
    {
        var events = await ReadAsync(Demo with { Minutes = 2, Speed = speed });

        events[0].Value.ShouldBeOfType<ConnectionStateChanged>().State.ShouldBe(ConnectionState.InSession);
        var session = events[1].Value.ShouldBeOfType<SessionStarted>().Session;
        session.PlayerName.ShouldBe("Eva Petrov");
        ((int)session.SessionType).ShouldBe(2, "the number that RaceRoom has for a race");
        events[^2].Value.ShouldBeOfType<SessionEnded>().RecordingId.ShouldBe(session.RecordingId);

        var samples = Of<TelemetrySampleReceived<RaceRoomReading>>(events).Select(received => received.Sample).ToList();
        samples.Select(reading => reading.SequenceNumber).ShouldBe(Enumerable.Range(0, samples.Count).Select(number => (long)number));
        // In the game's steps of 2.5 ms, usually about 16 ms apart, and now and then with a hole.
        var ticks = samples.Zip(samples.Skip(1), (one, next) => (next.Sample.SimulationTime - one.Sample.SimulationTime) / 0.0025).ToList();
        ticks.ShouldAllBe(apart => Math.Abs(apart - Math.Round(apart)) < 1e-3 && apart > 2.9 && apart < 27.1);
        ticks.Average().ShouldBe(6.4, 0.15);
        ticks.Average(apart => apart > 8.1 ? 1.0 : 0).ShouldBe(0.043, 0.012);
        var moving = samples.Zip(samples.Skip(1)).Where(pair => pair.First.Sample.Speed > 10).ToList();
        moving.Average(pair => pair.First.Sample.TrackPositionFraction == pair.Second.Sample.TrackPositionFraction ? 1.0 : 0).ShouldBe(0.36, 0.04);
        moving.ShouldAllBe(pair => pair.First.Sample.WorldPositionX != pair.Second.Sample.WorldPositionX);
        samples.Count(reading => reading.OperatingWindows is not null).ShouldBe(1);
        samples.Zip(samples.Skip(1)).Where(pair => pair.First.Sample.Speed > 10 && pair.First.Sample.LapNumber > 1).ShouldAllBe(pair =>
            pair.Second.Sample.LapNumber > pair.First.Sample.LapNumber == pair.Second.Sample.TrackPositionFraction < pair.First.Sample.TrackPositionFraction,
            "the lap and the place change together");

        var standings = Of<StandingsUpdated>(events).Select(updated => updated.Standings).ToList();
        ((double)standings.Count / samples.Count).ShouldBe(0.16, tolerance: 0.02);
        var laps = Of<LapCompleted>(events).Select(completed => completed.Lap.LapNumber).ToList();
        laps.ShouldBe(Enumerable.Range(1, laps.Count));
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i].Value is LapCompleted { Lap: var lap })
            {
                events[i - 1].Value.ShouldBeOfType<TelemetrySampleReceived<RaceRoomReading>>()
                    .Sample.Sample.LapNumber.ShouldBe(lap.LapNumber + 1, "the connector reports the lap after the first sample of the next");
            }
        }

        var result = standings[^1].Drivers;
        result.Select(driver => driver.Position).ShouldBe(Enumerable.Range(1, 30).Cast<int?>());
        result.Single(driver => driver.SimDriverId == session.SimDriverId).CompletedLaps.ShouldBe(laps.Count);
        result.Count(driver => driver.FinishStatus == DriverFinishStatus.Finished).ShouldBe(29);
        standings.ShouldContain(moment => moment.Drivers.Count == 29);
    }

    [Fact]
    public async Task Two_drivers_with_the_same_start_see_the_same_race_almost_alike()
    {
        var (first, second) = (
            await ReadAsync(new SimulationOptions { Seed = 5, Minutes = 1, Start = Start, Clock = 10 }),
            await ReadAsync(new SimulationOptions { Seed = 5, Minutes = 1, Start = Start, Clock = 500, Drive = "DPi:3" }));
        var (one, two) = (Of<StandingsUpdated>(first), Of<StandingsUpdated>(second));

        // They don't look at the same moments, and each sees the others a little late.
        var exactlyAlike = 0;
        for (var i = 0; i < Math.Min(one.Count, two.Count); i += 50)
        {
            (two[i].Standings.SimulationTime - one[i].Standings.SimulationTime)!.Value.ShouldBe(490, 0.2);
            two[i].Standings.Drivers.Select(driver => driver.DisplayName).ShouldBe(one[i].Standings.Drivers.Select(driver => driver.DisplayName), ignoreOrder: true);
            foreach (var driver in one[i].Standings.Drivers)
            {
                var (here, there) = (driver.TrackPositionFraction!.Value, two[i].Standings.Drivers.Single(other => other.DisplayName == driver.DisplayName).TrackPositionFraction!.Value);
                exactlyAlike += here == there ? 1 : 0;
                Math.Min(Math.Abs(here - there), 1 - Math.Abs(here - there)).ShouldBeLessThan(0.02f);
            }
        }

        // Only those that stand on the grid or beside the track.
        exactlyAlike.ShouldBeInRange(30, 60);

        Of<SessionStarted>(second).Single().Session.SimDriverId.ShouldNotBe(Of<SessionStarted>(first).Single().Session.SimDriverId);
        // Everybody is known by the same id for both, and the same three are computer drivers.
        two[0].Standings.Drivers.Select(driver => (driver.SimDriverId, driver.IsComputer))
            .ShouldBe(one[0].Standings.Drivers.Select(driver => (driver.SimDriverId, driver.IsComputer)), ignoreOrder: true);
        one[0].Standings.Drivers.Count(driver => driver.IsComputer).ShouldBe(3);
    }

    [Fact]
    public void Nobody_is_on_two_servers()
    {
        var there = Enumerable.Range(1, 9).Select(server =>
        {
            var options = new SimulationOptions { Seed = 5, Server = server, Cars = "GTR3=60" };
            return new DriverView(options, new Race(RacePlan.For(options, RaceRoomSession.Race, 60)), slot: 0, Guid.NewGuid(), Start).Standings().Drivers;
        }).ToList();

        there.SelectMany(drivers => drivers.Select(driver => driver.SimDriverId)).ShouldBeUnique();
        there.SelectMany(drivers => drivers.Select(driver => driver.DisplayName)).ShouldBeUnique();
    }

    [Fact]
    public void The_command_line_mixes_with_the_collectors_own()
    {
        var options = SimulationOptions.From(CollectorCommandLine.Expand(["--minutes", "2.5", "--speed", "4", "--session", "Practice", "--seed", "3", "--ingest"]));

        options.ShouldBe(new SimulationOptions { Minutes = 2.5, Speed = 4, Session = SessionChoice.Practice, Seed = 3 });
        SimulationOptions.From(["--scenario", "demo", "--seed", "0"]).ShouldBe(Demo with { Seed = 0 });
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--seed", "-1"]));
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--clock", "NaN"]));
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--session", "-1"]));
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--session", "Endless", "--speed", "4"]));
    }

    [Theory]
    [InlineData("Hypercar=2,GTR3=4", null, "GTR3", 2)]
    [InlineData("Hypercar=2,GTR3=4", "gtr3", "GTR3", 1)]
    [InlineData("GTR3=4,Hypercar=2", "GTR3:4", "GTR3", 4)]
    [InlineData("GTR3=4", "Porsche 911 GT3 R (992)", "GTR3", 2)]
    [InlineData("GTR3=5", "Ferrari 296 GT3:2", "GTR3", 4)]
    public async Task The_driver_gets_the_car_that_was_asked_for(string cars, string? drive, string carClass, int number)
    {
        var options = SimulationOptions.From(["--cars", cars, "--seed", "1", "--minutes", "1", .. drive is null ? [] : (string[])["--drive", drive]]);
        var events = await ReadAsync(options);

        var car = options.Field[options.Driver];
        (car.Class.Name, car.Number).ShouldBe((carClass, number));
        var session = Of<SessionStarted>(events).Single().Session;
        (session.SimCarId, session.SimLiveryId).ShouldBe(($"{car.Model.Id}", $"{car.Livery.Id}"));
        var standings = Of<StandingsUpdated>(events)[0].Standings;
        standings.Drivers.Count.ShouldBe(options.Field.Count);
        standings.Drivers.Single(driver => driver.SimDriverId == session.SimDriverId).SimCarId.ShouldBe(session.SimCarId);
    }

    [Fact]
    public async Task Cars_have_the_ids_of_the_game_and_the_number_that_is_painted_on_them()
    {
        var events = await ReadAsync(SimulationOptions.From(["--cars", "DPi=10,GTR3=4", "--drive", "Ferrari 296 GT3:2", "--seed", "1", "--minutes", "1"]));

        var session = Of<SessionStarted>(events).Single().Session;
        (session.SimCarId, session.SimCarClassId).ShouldBe(("12405", "1703"));
        var vehicle = RaceRoomDetails.FromJson<RaceRoomSessionDetails>(session.Details)!.Vehicle!;
        (vehicle.CarNumber, vehicle.LiveryId, vehicle.ModelId, vehicle.ClassId).ShouldBe((62, 12473, 12405, 1703));
        var drivers = Of<StandingsUpdated>(events)[0].Standings.Drivers;
        drivers.Single(driver => driver.SimDriverId == session.SimDriverId).CarNumber.ShouldBe(62);
        // The game drives every tenth car, and the connector makes its id of the name and the livery.
        var computer = drivers.Single(driver => driver.IsComputer);
        (computer.CarNumber, computer.SimCarId, computer.SimCarClassId).ShouldBe((12, "11342", "12003"));
        computer.SimDriverId.ShouldEndWith(":11951");
    }

    [Theory]
    [InlineData("Hypercar=15")]
    [InlineData("DPi=24")]
    [InlineData("GTR3=21")]
    [InlineData(Field.Usual)]
    public void No_two_cars_look_the_same_as_long_as_there_are_other_liveries(string cars)
    {
        var field = Races.FieldOf(cars);

        field.Select(car => car.Livery.Id).ShouldBeUnique();
        field.Select(car => car.Livery.Number).ShouldBeUnique();
        field.ShouldAllBe(car => car.Model.Liveries.Contains(car.Livery));
    }

    [Theory]
    [InlineData("GT4=3", null, "no class 'GT4'")]
    [InlineData("DPi=61", null, "1 to 60")]
    [InlineData("DPi=0", null, "1 to 60")]
    [InlineData("DPi", null, "This is not right: 'DPi'")]
    [InlineData("DPi=3,DPi=4", null, "each class once")]
    [InlineData("DPi=3", "DPi:4", "DPi:1 to DPi:3 (Mazda RT24 P DPi)")]
    [InlineData("DPi=3", "DPi:0", "no 'DPi:0'")]
    [InlineData("DPi=3", "Porsche 963", "no 'Porsche 963'")]
    [InlineData("DPi=12", "DPi:10", "the game drives 'DPi:10'")]
    public void A_field_or_a_car_that_cannot_be_says_what_is_wrong(string cars, string? drive, string message)
    {
        string[] args = ["--cars", cars, .. drive is null ? [] : (string[])["--drive", drive]];

        Should.Throw<ValidationException>(() => SimulationOptions.From(args)).Message.ShouldContain(message);
    }

    [Fact]
    public async Task A_driver_who_is_missing_for_the_others_still_sees_itself()
    {
        var events = await ReadAsync(Demo with { Minutes = 2, Drive = "DPi" });
        var me = Of<SessionStarted>(events).Single().Session.SimDriverId;
        var own = Of<StandingsUpdated>(events);
        var other = Of<StandingsUpdated>(await ReadAsync(Demo with { Minutes = 2, Drive = "DPi:2" }));

        own.ShouldAllBe(updated => updated.Standings.Drivers.Count == 30);
        own.ShouldAllBe(updated => updated.Standings.Drivers.Any(driver => driver.SimDriverId == me));
        other.ShouldContain(updated => updated.Standings.Drivers.Count == 29);
    }

    [Fact]
    public async Task Somebody_who_starts_later_joins_the_race_where_it_is_by_then()
    {
        var events = await ReadAsync(Demo with { Minutes = 5, Start = Start.AddMinutes(-3) });

        Of<SessionStarted>(events).Single().Session.StartedAtUtc.ShouldBe(Start.AddMinutes(-3));
        var standings = Of<StandingsUpdated>(events).Select(updated => updated.Standings).ToList();
        standings[0].CapturedAtUtc.ShouldBe(Start, TimeSpan.FromSeconds(3));
        standings[0].Drivers.ShouldAllBe(driver => driver.Position == 30 || driver.CompletedLaps > 0);
        Of<LapCompleted>(events)[0].Lap.LapNumber.ShouldBeGreaterThan(1);
    }

    [Fact]
    public async Task A_weekend_is_reported_as_three_sessions_and_can_be_joined_in_the_second()
    {
        var weekend = new SimulationOptions { Seed = 5, Minutes = 4, Session = SessionChoice.Weekend, Cars = "DPi=4" };
        var all = Of<SessionStarted>(await ReadAsync(weekend)).Select(started => started.Session).ToList();
        all.Select(session => (int)session.SessionType).ShouldBe([0, 1, 2]);

        // While the others are in the middle of the qualifying.
        var late = all[1].StartedAtUtc - all[0].StartedAtUtc + TimeSpan.FromSeconds(30);
        var events = await ReadAsync(weekend with { Start = Start - late });
        var joined = Of<SessionStarted>(events).Select(started => started.Session).ToList();
        joined.Select(session => (int)session.SessionType).ShouldBe([1, 2]);
        joined.Select(session => session.StartedAtUtc + late).ShouldBe(all.Skip(1).Select(session => session.StartedAtUtc));
        Of<SessionEnded>(events).Select(ended => ended.RecordingId).ShouldBe(joined.Select(session => session.RecordingId));
    }

    [Fact]
    public async Task Somebody_who_joins_late_reports_the_same_as_somebody_who_was_there()
    {
        var weekend = new SimulationOptions { Seed = 5, Minutes = 4, Session = SessionChoice.Weekend, Cars = "GTR3=4" };
        var all = await ReadAsync(weekend);
        // In the middle of the qualifying.
        var late = Of<SessionStarted>(all)[1].Session.StartedAtUtc - Start + TimeSpan.FromSeconds(100);
        var joined = await ReadAsync(weekend with { Start = Start - late });
        var other = await ReadAsync(weekend with { Start = Start - late, Drive = "GTR3:3" });

        // The time of a place in the weekend, and what was reported about the car then.
        static List<(DateTimeOffset At, RaceRoomTelemetrySample Sample)> Samples(List<TelemetryEvent<RaceRoomReading>> events, TimeSpan shift) =>
            [.. Of<TelemetrySampleReceived<RaceRoomReading>>(events).Select(received => (received.Sample.Timestamp + shift, received.Sample.Sample))];
        var there = Samples(all, TimeSpan.Zero).ToDictionary(sample => sample.At, sample => sample.Sample);
        var same = Samples(joined, late).Where(sample => there.ContainsKey(sample.At)).ToList();
        same.Count.ShouldBeGreaterThan(5000);
        same.ShouldAllBe(sample => sample.Sample.TyreWearFl == there[sample.At].TyreWearFl
            && sample.Sample.BrakeTempFl == there[sample.At].BrakeTempFl
            && sample.Sample.FuelLeft == there[sample.At].FuelLeft);

        var last = Of<StandingsUpdated>(all)[^1].Standings.Drivers.Select(driver => (driver.DisplayName, driver.CompletedLaps, driver.BestLapTime));
        Of<StandingsUpdated>(joined)[^1].Standings.Drivers.Select(driver => (driver.DisplayName, driver.CompletedLaps, driver.BestLapTime)).ShouldBe(last);
        Of<StandingsUpdated>(other)[^1].Standings.Drivers.Select(driver => (driver.DisplayName, driver.CompletedLaps, driver.BestLapTime)).ShouldBe(last);
    }

    [Fact]
    public async Task Somebody_can_join_in_the_last_lap_after_the_time_ran_out()
    {
        var events = await ReadAsync(Demo with { Minutes = 2, Start = Start.AddSeconds(-125) });

        Of<StandingsUpdated>(events)[0].Standings.CapturedAtUtc.ShouldBe(Start, TimeSpan.FromSeconds(3));
        Of<StandingsUpdated>(events)[0].Standings.SecondsRemaining.ShouldBe(0);
    }

    [Fact]
    public async Task A_race_of_last_week_is_driven_from_its_beginning_and_not_all_at_once()
    {
        var start = Start.AddDays(-7);
        var clock = new FakeTimeProvider(Start);
        var ct = TestContext.Current.CancellationToken;
        await using var source = new SimulatedRaceSource(Demo with { Minutes = 1, Start = start }, TimeSpan.FromSeconds(1), clock);
        await using var reader = source.ReadAllAsync(ct).GetAsyncEnumerator(ct);
        (await reader.MoveNextAsync()).ShouldBeTrue();
        reader.Current.Value.ShouldBeOfType<ConnectionStateChanged>().OccurredAtUtc.ShouldBe(start);
        (await reader.MoveNextAsync()).ShouldBeTrue();

        var next = reader.MoveNextAsync();
        next.IsCompleted.ShouldBeFalse("nothing has happened yet");
        clock.Advance(TimeSpan.FromSeconds(1));
        var samples = 0;
        for (; await next; next = reader.MoveNextAsync())
        {
            samples += reader.Current.Value is TelemetrySampleReceived<RaceRoomReading> ? 1 : 0;
            if (samples == 55)
            {
                break;
            }
        }

        clock.Advance(TimeSpan.Zero);
        reader.Current.Value.ShouldBeOfType<TelemetrySampleReceived<RaceRoomReading>>().OccurredAtUtc.ShouldBe(start.AddSeconds(0.9), TimeSpan.FromSeconds(0.2));
    }

    [Fact]
    public async Task The_fuel_of_a_lap_is_the_most_that_was_burnt_in_one()
    {
        var events = await ReadAsync(Demo with { Minutes = 5 });

        var samples = Of<TelemetrySampleReceived<RaceRoomReading>>(events).Select(received => received.Sample.Sample).ToList();
        var laps = Of<LapCompleted>(events).Take(2).Select(completed => completed.Lap).ToList();
        var burnt = laps.Select(lap => samples.Where(sample => sample.LapNumber == lap.LapNumber).ToList())
            .Select(inLap => (double)inLap[0].FuelLeft - inLap[^1].FuelLeft).ToList();
        laps[0].Details!.Value.GetProperty("fuelUsed").GetDouble().ShouldBe(burnt[0], 0.01);
        laps[1].Details!.Value.GetProperty("fuelUsed").GetDouble().ShouldBe(burnt.Max(), 0.01);
        Of<LapCompleted>(events).Select(completed => completed.Lap.IsValid).Take(4).ShouldBe([true, true, false, true]);
    }

    [Fact]
    public async Task Without_an_end_everybody_drives_the_weekend_that_the_clock_says()
    {
        var endless = new SimulationOptions { Seed = 1, Minutes = 2, Session = SessionChoice.Endless, Cars = "DPi=3" };
        var (number, began, _) = endless.Now(Start);
        var (next, nextBegan, _) = endless.Now(began.AddMinutes(20));
        next.ShouldBeGreaterThan(number);

        // One of them is there from the beginning, and the other one comes in the middle of a race.
        var there = await SessionsAsync(endless, began, 5);
        var late = await SessionsAsync(endless with { Drive = "DPi:3" }, there[2].StartedAtUtc.AddSeconds(30), 3);

        there[0].StartedAtUtc.ShouldBe(began);
        there.Select(session => (int)session.SessionType).ShouldBe([0, 1, 2, 0, 1]);
        there.Take(3).Select(session => session.TrackName).Distinct().Count().ShouldBe(1);
        there[3].TrackName.ShouldNotBe(there[2].TrackName, "the hub would take them for one session");
        late.Select(session => (session.StartedAtUtc, session.TrackName, session.SessionType))
            .ShouldBe(there.Skip(2).Select(session => (session.StartedAtUtc, session.TrackName, session.SessionType)));
    }

    [Fact]
    public async Task Somebody_who_comes_after_a_weekend_waits_for_the_next_one()
    {
        var endless = new SimulationOptions { Seed = 1, Minutes = 2, Session = SessionChoice.Endless, Cars = "DPi=3" };
        var (number, _, _) = endless.Now(Start);
        var next = Start;
        while (endless.Now(next).Number == number)
        {
            next += TimeSpan.FromSeconds(1);
        }

        (await SessionsAsync(endless, next.AddSeconds(-2), 1))[0].StartedAtUtc.ShouldBe(next, TimeSpan.FromSeconds(1));
    }

    /// <summary>The computer slept, and another driver is in the next weekend already.</summary>
    [Theory]
    [InlineData(30)]
    [InlineData(4000)]
    public async Task Somebody_who_slept_leaves_the_weekend_that_is_over(int secondsInto)
    {
        var ct = TestContext.Current.CancellationToken;
        var endless = new SimulationOptions { Seed = 1, Minutes = 2, Session = SessionChoice.Endless, Cars = "DPi=3" };
        var (_, began, next) = endless.Now(Start);
        var clock = new FakeTimeProvider(began);
        await using var source = new SimulatedRaceSource(endless, TimeSpan.FromMilliseconds(100), clock);
        var events = new List<TelemetryEvent<RaceRoomReading>>();
        await using var reader = source.ReadAllAsync(ct).GetAsyncEnumerator(ct);
        while (Of<SessionStarted>(events).Count < 2)
        {
            var read = reader.MoveNextAsync();
            while (!read.IsCompleted)
            {
                clock.Advance(events.Count > 0 && clock.GetUtcNow() < next ? next.AddSeconds(secondsInto) - clock.GetUtcNow() : TimeSpan.FromSeconds(1));
                await Task.Yield();
            }

            (await read).ShouldBeTrue();
            events.Add(reader.Current);
        }

        Of<SessionEnded>(events).Count.ShouldBe(1);
        // Without the rest of the weekend, which would be some twenty thousand.
        Of<TelemetrySampleReceived<RaceRoomReading>>(events).Count.ShouldBeLessThan(500);
        var expected = await SessionsAsync(endless with { Drive = "DPi:3" }, next.AddSeconds(secondsInto), 1);
        Of<SessionStarted>(events)[1].Session.TrackName.ShouldBe(expected[0].TrackName);
        Of<SessionStarted>(events)[1].Session.StartedAtUtc.ShouldBe(expected[0].StartedAtUtc);
    }

    private static async Task<List<SessionInfo>> SessionsAsync(SimulationOptions options, DateTimeOffset now, int count) =>
        Of<SessionStarted>(await ReadAsync(options, now, count)).ConvertAll(started => started.Session);

    private static SimulationOptions Demo { get; } = new() { Scenario = Scenario.Demo };

    private static List<T> Of<T>(IEnumerable<TelemetryEvent<RaceRoomReading>> events) => [.. events.Select(item => item.Value).OfType<T>()];

    private static async Task<List<TelemetryEvent<RaceRoomReading>>> ReadAsync(SimulationOptions options, DateTimeOffset? now = null, int sessions = int.MaxValue)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(now ?? Start);
        await using var source = new SimulatedRaceSource(options, TimeSpan.FromMilliseconds(100), clock);
        var events = new List<TelemetryEvent<RaceRoomReading>>();
        await using var reader = source.ReadAllAsync(ct).GetAsyncEnumerator(ct);
        while (true)
        {
            var next = reader.MoveNextAsync();
            while (!next.IsCompleted)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await Task.Yield();
            }

            if (!await next)
            {
                return events;
            }

            events.Add(reader.Current);
            if (reader.Current.Value is SessionStarted && --sessions == 0)
            {
                return events;
            }
        }
    }
}
