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
        var events = await ReadAsync(new SimulationOptions { Minutes = 2, Speed = speed });

        events[0].Value.ShouldBeOfType<ConnectionStateChanged>().State.ShouldBe(ConnectionState.InSession);
        var session = events[1].Value.ShouldBeOfType<SessionStarted>().Session;
        session.PlayerName.ShouldBe("Simulated");
        ((int)session.SessionType).ShouldBe(2, "the number that RaceRoom has for a race");
        events[^2].Value.ShouldBeOfType<SessionEnded>().SessionId.ShouldBe(session.SessionId);

        var samples = Of<TelemetrySampleReceived<RaceRoomReading>>(events).Select(received => received.Sample).ToList();
        samples.Select(reading => reading.SequenceNumber).ShouldBe(Enumerable.Range(0, samples.Count).Select(number => (long)number));
        samples.Zip(samples.Skip(1)).ShouldAllBe(pair =>
            Math.Abs(pair.Second.Sample.SimulationTime - pair.First.Sample.SimulationTime - 1 / 60.0) < 1e-6);
        samples.Count(reading => reading.OperatingWindows is not null).ShouldBe(1);

        var standings = Of<StandingsUpdated>(events).Select(updated => updated.Standings).ToList();
        ((double)standings.Count / samples.Count).ShouldBe(0.1, tolerance: 0.07);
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
        result.Single(driver => driver.SimDriverId == standings[^1].LocalSimDriverId).CompletedLaps.ShouldBe(laps.Count);
        result.Count(driver => driver.FinishStatus == DriverFinishStatus.Finished).ShouldBe(29);
        standings.ShouldContain(moment => moment.Drivers.Count == 29);
    }

    [Fact]
    public async Task Two_drivers_with_the_same_start_see_the_same_race_with_different_clocks()
    {
        var one = Of<StandingsUpdated>(await ReadAsync(new SimulationOptions { Minutes = 1, Start = Start, Clock = 10 }));
        var two = Of<StandingsUpdated>(await ReadAsync(new SimulationOptions { Minutes = 1, Start = Start, Clock = 500, Driver = 3 }));

        one.Count.ShouldBe(two.Count);
        for (var i = 0; i < one.Count; i += 50)
        {
            two[i].Standings.Drivers.Select(Seen).ShouldBe(one[i].Standings.Drivers.Select(Seen));
            (two[i].Standings.SimulationTime - one[i].Standings.SimulationTime)!.Value.ShouldBe(490, 1e-6);
        }

        two[0].Standings.LocalSimDriverId.ShouldNotBe(one[0].Standings.LocalSimDriverId);

        static (string, int?, float?, bool?) Seen(DriverStanding driver) =>
            (driver.DisplayName, driver.CompletedLaps, driver.TrackPositionFraction, driver.InPitLane);
    }

    [Fact]
    public void The_command_line_mixes_with_the_collectors_own()
    {
        var options = SimulationOptions.From(CollectorCommandLine.Expand(["--live", "--minutes", "2.5", "--speed", "4", "--session", "Practice", "--ingest"]));

        options.ShouldBe(new SimulationOptions { Minutes = 2.5, Speed = 4, Session = RaceRoomSession.Practice });
        SimulationOptions.From([]).ShouldBe(new SimulationOptions());
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--driver", "31"]));
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--clock", "NaN"]));
        Should.Throw<ValidationException>(() => SimulationOptions.From(["--session", "-1"]));
    }

    [Fact]
    public async Task The_driver_with_the_telemetry_is_always_in_the_timing()
    {
        var events = await ReadAsync(new SimulationOptions { Minutes = 2, Driver = 9 });

        var standings = Of<StandingsUpdated>(events).Select(updated => updated.Standings).ToList();
        standings.ShouldAllBe(moment => moment.Drivers.Any(driver => driver.SimDriverId == moment.LocalSimDriverId));
        standings.ShouldContain(moment => moment.Drivers.Count == 29);
    }

    private static List<T> Of<T>(IEnumerable<TelemetryEvent<RaceRoomReading>> events) => [.. events.Select(item => item.Value).OfType<T>()];

    private static async Task<List<TelemetryEvent<RaceRoomReading>>> ReadAsync(SimulationOptions options)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeTimeProvider(Start);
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
        }
    }
}
