using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Replay.RaceRoom.Playback;
using RaceIntelligence.Replay.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Replay.RaceRoom.Tests;

public sealed class StoredTimingTests
{
    private static readonly Dictionary<int, CarHistory> Cars =
        new() { [1] = new(Recorded.Driver(1)), [2] = new(Recorded.Driver(2)) };

    private static TimingSnapshot Snapshot(double seconds, params TimingCar[] cars) => new()
    {
        SnapshotNumber = 0,
        CapturedAtUtc = Recorded.At(seconds),
        SimulationTime = 100 + seconds,
        SectorStarts = [0, 0.5f],
        SectorYellows = [true, null],
        Cars = [.. cars],
    };

    private static SessionStandings At(double seconds, TimingSnapshot before, TimingSnapshot? after) =>
        StoredTiming.At(Recorded.RecordingId, Cars, before, after, Recorded.At(seconds));

    private static float Place(DriverStanding car) => car.TrackPositionFraction.ShouldNotBeNull();

    [Fact]
    public void The_cars_and_the_game_clock_move_evenly_between_two_snapshots()
    {
        var before = Snapshot(0, Recorded.Car(1, 5));
        var after = Snapshot(0.5, Recorded.Car(1, 5.5));

        var standings = At(0.2, before, after);

        standings.SimulationTime.ShouldBe(100.2);
        var car = standings.Drivers.ShouldHaveSingleItem();
        Place(car).ShouldBe(5.2f / 20, 0.0001f);
        car.CurrentLapTime.ShouldNotBeNull().TotalSeconds.ShouldBe(5.2, 0.001);
        car.DisplayName.ShouldBe("Driver 1");
        standings.Sectors.ShouldBe([new TrackSector { Start = 0, Yellow = true }, new TrackSector { Start = 0.5f }]);
    }

    [Fact]
    public void A_new_lap_does_not_start_with_the_time_of_the_last_one()
    {
        var after = Recorded.Car(1, 20.2) with { CurrentLapTimeMs = null };

        At(0.4, Snapshot(0, Recorded.Car(1, 19.7)), Snapshot(0.5, after)).Drivers.Single().CurrentLapTime.ShouldBeNull();
    }

    [Theory]
    [InlineData(0.29, 0)]
    [InlineData(0.31, 1)]
    public void What_belongs_to_a_lap_changes_when_the_car_is_on_the_line(double seconds, int completedLaps)
    {
        // The car crosses the line 0.3 seconds in.
        var car = At(seconds, Snapshot(0, Recorded.Car(1, 19.7)), Snapshot(0.5, Recorded.Car(1, 20.2))).Drivers.Single();

        car.CompletedLaps.ShouldBe(completedLaps);
        car.PreviousLapTime.ShouldBe(completedLaps == 0 ? null : TimeSpan.FromSeconds(20));
        (Place(car) > 0.5f).ShouldBe(completedLaps == 0);
        car.CurrentLapTime.ShouldNotBeNull().TotalSeconds.ShouldBe(completedLaps == 0 ? 19.99 : 0.01, 0.001);
    }

    /// <summary>What the last and the best lap are after each lap.</summary>
    [Fact]
    public void The_last_and_the_best_lap_are_those_of_that_moment()
    {
        var car = Recorded.Driver(1);
        var history = new CarHistory(car with
        {
            Entry = car.Entry with { EarlierBestLapTimeMs = 19_500, EarlierBestSectorTimesMs = [19_500] },
            Laps =
            [
                Recorded.Lap(1, 3, 20),
                Recorded.Lap(1, 4, 18) with { IsValid = false },
                Recorded.Lap(1, 5, 19) with { IsValid = null },
                Recorded.Lap(1, 6, null),
            ],
        });

        (float?, float?, float?) After(int? laps)
        {
            var (last, best, sectors) = history.After(laps, Recorded.At(1_000));
            return (last?.LapTimeMs, best, sectors.Single());
        }

        After(null).ShouldBe((null, 19_500, 19_500));
        After(2).ShouldBe((null, 19_500, 19_500));
        After(3).ShouldBe((20_000, 19_500, 19_500));
        After(4).ShouldBe((18_000, 19_500, 19_500));
        After(5).ShouldBe((19_000, 19_000, 19_000));
        After(6).ShouldBe((null, 19_000, 19_000));
        // After the flag, where laps are not counted.
        After(7).ShouldBe((null, 19_000, 19_000));
        new CarHistory(car with { Laps = [] }).After(5, Recorded.At(1_000)).ShouldBe((null, null, Array.Empty<float?>()));
    }

    [Fact]
    public void A_driver_who_starts_again_does_not_have_the_laps_that_come_later()
    {
        var car = Recorded.Driver(1);
        var history = new CarHistory(car with
        {
            Entry = car.Entry with { CountedFromUtc = Recorded.At(480) },
            Laps = [Recorded.Lap(1, 1, 20)],
        });

        // Lap 1 of the first start is not stored any more.
        history.After(1, Recorded.At(100)).Last.ShouldBeNull();
        history.After(1, Recorded.At(500)).Last!.LapTimeMs.ShouldBe(20_000);
    }

    [Fact]
    public void A_car_that_rolls_back_over_the_line_keeps_its_lap()
    {
        var car = At(0.4, Snapshot(0, Recorded.Car(1, 20.1)), Snapshot(0.5, Recorded.Car(1, 19.9))).Drivers.Single();

        car.CompletedLaps.ShouldBe(1);
        Place(car).ShouldBeGreaterThan(0.99f);
    }

    [Fact]
    public void Positions_are_those_of_one_snapshot_so_that_two_cars_never_share_one()
    {
        var before = Snapshot(0, Recorded.Car(1, 5) with { Position = 1 }, Recorded.Car(2, 4.9) with { Position = 2 });
        var after = Snapshot(0.5, Recorded.Car(1, 5.3) with { Position = 2 }, Recorded.Car(2, 5.5) with { Position = 1 });

        At(0.45, before, after).Drivers.Select(car => car.Position).ShouldBe([1, 2]);
    }

    [Fact]
    public void A_car_that_did_not_drive_from_one_place_to_the_other_is_not_moved()
    {
        var before = Snapshot(0, Recorded.Car(1, 5), Recorded.Car(2, 5));
        var after = Snapshot(0.5, Recorded.Car(1, 15));

        // One jumped, and the other is gone.
        At(0.25, before, after).Drivers.Select(Place).ShouldBe([0.25f, 0.25f]);
    }

    [Fact]
    public void Nothing_moves_when_the_snapshots_are_far_apart_or_there_is_no_next()
    {
        var before = Snapshot(0, Recorded.Car(1, 5));

        Place(At(1, before, Snapshot(4, Recorded.Car(1, 6))).Drivers.Single()).ShouldBe(0.25f);
        Place(At(1, before, null).Drivers.Single()).ShouldBe(0.25f);
    }
}
