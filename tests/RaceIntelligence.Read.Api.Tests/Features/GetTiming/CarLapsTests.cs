using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Features.GetTiming;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.GetTiming;

public sealed class CarLapsTests
{
    private readonly CarLaps _car = new();

    /// <summary>A car that is on this lap, this many seconds into it.</summary>
    private static TimingCar On(int lap, float seconds = 40, float place = 0.5f) => new()
    {
        EntryNumber = 4,
        Position = 3,
        CompletedLaps = lap - 1,
        CurrentLapTimeMs = seconds * 1000,
        TrackPositionFraction = place,
        PreviousLapTimeMs = lap > 1 ? 90_000 + lap : null,
        PreviousSectorTimesMs = lap > 1 ? [30_000, 60_000, 90_000 + lap] : [],
        CurrentLapValid = true,
        InPitLane = false,
        PitLaneState = PitLaneState.OnTrack,
        FinishStatus = DriverFinishStatus.None,
    };

    private static TimingCar InPits(int lap, PitLaneState state = PitLaneState.InPitLane) =>
        On(lap) with { InPitLane = true, PitLaneState = state };

    private CarTiming After(params (double At, TimingCar Car)[] moments)
    {
        foreach (var (at, car) in moments)
        {
            _car.Add(at, car);
        }

        return _car.ToResponse(new TimingEntry { EntryNumber = 4, IsLocal = false, DisplayName = "Anna" });
    }

    [Fact]
    public void A_lap_ends_between_two_moments()
    {
        var car = After(
            (0, On(1) with { Position = 8 }),
            (10, On(1, 89.7f, 0.99f) with { CurrentLapValid = false }),
            (10.5, On(2, 0.25f, 0.01f)));

        car.GridPosition.ShouldBe(8);
        car.Position.ShouldBe(3);
        var lap = car.Laps.ShouldHaveSingleItem();
        lap.LapNumber.ShouldBe(1);
        lap.CrossedAt.ShouldBe(10.25);
        lap.Position.ShouldBe(3);
        lap.LapTimeMs.ShouldBe(90_002);
        lap.SectorMs.ShouldBe([30_000, 60_000, 90_002]);
        // Not that of the new lap, which is valid.
        lap.IsValid.ShouldBe(false);
    }

    [Fact]
    public void The_place_says_when_it_crossed_the_line_if_the_lap_time_does_not()
    {
        // An invalid lap has no time, and the counter can change before the lap time starts again.
        foreach (var time in new float?[] { null, 89_900 })
        {
            var car = new CarLaps();
            car.Add(10, On(1, place: 0.98f));
            car.Add(10.5, On(2, place: 0.005f) with { CurrentLapTimeMs = time });
            car.ToResponse(new TimingEntry { EntryNumber = 4, IsLocal = false, DisplayName = "Anna" })
                .Laps[0].CrossedAt!.Value.ShouldBe(10.4, 0.0001);
        }
    }

    [Fact]
    public void Without_either_the_lap_before_and_its_time_do()
    {
        var car = After(
            (0, On(1, 89.5f)),
            (0.5, On(2, 0.25f)),
            (90, On(2)),
            (90.5, On(3, 60)));

        car.Laps[1].CrossedAt!.Value.ShouldBe(0.25 + 90.003, 0.001);
    }

    [Fact]
    public void Laps_that_nobody_saw_have_no_times()
    {
        var car = After((0, On(3)), (300, On(6, 0.1f)));

        car.GridPosition.ShouldBeNull();
        car.Laps.Select(lap => lap.LapNumber).ShouldBe([3, 4, 5]);
        car.Laps.ShouldAllBe(lap => lap.CrossedAt == null);
        car.Laps.Select(lap => lap.LapTimeMs).ShouldBe([null, null, 90_006]);
    }

    [Fact]
    public void Whether_a_lap_was_valid_is_not_known_from_an_earlier_one()
    {
        var car = After((0, On(3) with { CurrentLapValid = false }), (300, On(6, 0.1f)));

        car.Laps[^1].IsValid.ShouldBeNull();
    }

    [Fact]
    public void A_car_that_completes_no_lap_has_still_done_those_from_before()
    {
        var car = After((0, On(9)), (10, On(9, 50)));

        car.Laps.ShouldBeEmpty();
        car.CompletedLaps.ShouldBe(8);
    }

    [Fact]
    public void A_car_that_finished_still_has_when_its_status_goes_away()
    {
        var car = After(
            (0, On(5)),
            (0.5, On(6, 0.1f) with { FinishStatus = DriverFinishStatus.Finished }),
            (1, On(6) with { FinishStatus = DriverFinishStatus.Unavailable }));

        car.FinishStatus.ShouldBe(DriverFinishStatus.Finished);
    }

    [Fact]
    public void A_car_that_stands_on_the_line_crossed_it_when_it_was_first_there()
    {
        var car = After(
            (10, On(1, place: 1)),
            (10.5, On(2, place: 0) with { CurrentLapTimeMs = null }));

        car.Laps[0].CrossedAt.ShouldBe(10);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    public void The_last_lap_counts_and_what_comes_after_the_flag_does_not(double late)
    {
        var finished = On(6) with { FinishStatus = DriverFinishStatus.Finished };
        var car = After(
            (0, On(5)),
            (0.5, On(5) with { FinishStatus = late > 0 ? DriverFinishStatus.Finished : DriverFinishStatus.None }),
            (0.5 + late, On(late > 0 ? 6 : 5, 0.1f) with { FinishStatus = late > 0 ? DriverFinishStatus.Finished : DriverFinishStatus.None }),
            (1.5, finished with { CurrentLapTimeMs = 100 }),
            (80, finished with { InPitLane = true }),
            (95, finished with { CompletedLaps = 6, Position = 2 }));

        car.FinishStatus.ShouldBe(DriverFinishStatus.Finished);
        car.Laps.Select(lap => lap.LapNumber).ShouldBe([5]);
        car.Position.ShouldBe(2);
        car.PitVisits.ShouldBeEmpty();
    }

    [Fact]
    public void A_stop_is_from_one_end_of_the_pit_lane_to_the_other()
    {
        var car = After(
            (0, On(7)),
            (1, InPits(7)),
            (2, InPits(8, PitLaneState.Stopped)),
            (3, InPits(8)),
            (4, On(8)),
            (5, InPits(8)),
            (6, On(8)));

        car.PitVisits.ShouldBe([new PitVisit(7, 8, 3, true), new PitVisit(8, 8, 1, false)]);
    }

    [Fact]
    public void Only_a_stop_that_was_seen_from_the_beginning_counts()
    {
        After(
            (0, InPits(1)),
            (1, On(1)),
            (2, InPits(1)),
            // Nothing for so long that it could have been out and in again.
            (30, InPits(1)),
            (31, On(1))).PitVisits.ShouldBeEmpty();
    }

    [Fact]
    public void Another_start_begins_again()
    {
        var car = After(
            (0, On(1)),
            (1, On(2)),
            (2, On(2) with { FinishStatus = DriverFinishStatus.DidNotFinish }),
            (3, On(1) with { Position = 5 }),
            (90, On(1)),
            (90.5, On(2)));

        car.GridPosition.ShouldBe(5);
        car.Laps.ShouldHaveSingleItem().LapNumber.ShouldBe(1);
    }

    [Fact]
    public void The_time_is_that_of_the_game_and_never_goes_back()
    {
        var time = new SessionTime();
        var start = DateTimeOffset.UnixEpoch;

        double At(double seconds, double? simulation)
        {
            time.MoveTo(start.AddSeconds(seconds), simulation);
            return time.Seconds;
        }

        At(0, 60).ShouldBe(0);
        At(0.5, 60.5).ShouldBe(0.5);
        // Paused.
        At(20, 60.5).ShouldBe(0.5);
        // Not reported for a moment.
        At(21, null).ShouldBe(1.5);
        At(22, 62.5).ShouldBe(2.5);
        // Another start.
        At(23, 3).ShouldBe(2.5);
        At(24, 4).ShouldBe(3.5);
    }
}
