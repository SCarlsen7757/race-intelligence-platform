using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Replay.RaceRoom.Playback;
using RaceIntelligence.Replay.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Replay.RaceRoom.Tests;

public sealed class StoredTimingTests
{
    private static readonly Dictionary<int, TimingEntry> Entries =
        new() { [1] = Recorded.Entry(1), [2] = Recorded.Entry(2) };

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
        StoredTiming.At(Recorded.RecordingId, Entries, before, after, Recorded.At(seconds));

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
