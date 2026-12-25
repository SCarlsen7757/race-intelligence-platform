using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests;

public sealed class CarLapsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static TimeSpan Ms(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    /// <summary>A car that is on this lap, this many seconds into it.</summary>
    private static DriverStanding On(int lap, double seconds = 40, float place = 0.5f) => new()
    {
        DisplayName = "Anna",
        SimDriverId = "4242",
        Position = 3,
        CompletedLaps = lap - 1,
        CurrentLapTime = TimeSpan.FromSeconds(seconds),
        TrackPositionFraction = place,
        PreviousLapTime = lap > 1 ? Ms(90_000 + lap) : null,
        PreviousSectorTimes = lap > 1 ? [Ms(30_000), Ms(60_000), Ms(90_000 + lap)] : [],
        CurrentLapValid = true,
        InPitLane = false,
        PitLaneState = PitLaneState.OnTrack,
        FinishStatus = DriverFinishStatus.None,
    };

    private static DriverStanding InPits(int lap, PitLaneState state = PitLaneState.InPitLane) =>
        On(lap) with { InPitLane = true, PitLaneState = state };

    private sealed record Result(SessionEntry Entry, List<TimedLap> Laps, List<PitVisit> PitVisits)
    {
        /// <summary>When a lap ended, in seconds since the start.</summary>
        public double? CrossedAt(int index) => (Laps[index].CrossedAtUtc - Start)?.TotalSeconds;
    }

    private static Result After(params (double At, DriverStanding Car)[] moments)
    {
        var (laps, visits) = (new List<TimedLap>(), new List<PitVisit>());
        var car = new CarLaps(4, laps, visits);
        foreach (var (at, standing) in moments)
        {
            car.Add(at, Start.AddSeconds(at), standing);
        }

        car.Close();

        return new(car.Entry, laps, visits);
    }

    [Fact]
    public void A_lap_ends_between_two_moments()
    {
        var car = After(
            (0, On(1) with { Position = 8 }),
            (10, On(1, 89.7, 0.99f) with { CurrentLapValid = false }),
            (10.5, On(2, 0.25, 0.01f)));

        car.Entry.GridPosition.ShouldBe(8);
        car.Entry.Position.ShouldBe(3);
        car.Entry.CompletedLaps.ShouldBe(1);
        car.Entry.LastSeenAtUtc.ShouldBe(Start.AddSeconds(10.5));
        car.Entry.FirstSeenAtUtc.ShouldBe(Start);
        var lap = car.Laps.ShouldHaveSingleItem();
        (lap.EntryNumber, lap.LapNumber).ShouldBe((4, 1));
        lap.CrossedAtUtc.ShouldBe(Start.AddSeconds(10.25));
        lap.GameSeconds.ShouldBe(10.25);
        lap.Position.ShouldBe(3);
        lap.LapTimeMs.ShouldBe(90_002);
        lap.SectorTimesMs.ShouldBe([30_000, 60_000, 90_002]);
        // Not that of the new lap, which is valid.
        lap.IsValid.ShouldBe(false);
    }

    [Fact]
    public void The_place_says_when_it_crossed_the_line_if_the_lap_time_does_not()
    {
        // An invalid lap has no time, and the counter can change before the lap time starts again.
        foreach (var time in new TimeSpan?[] { null, Ms(89_900) })
        {
            After((10, On(1, place: 0.98f)), (10.5, On(2, place: 0.005f) with { CurrentLapTime = time }))
                .CrossedAt(0)!.Value.ShouldBe(10.4, 0.0001);
        }
    }

    [Fact]
    public void Without_either_the_lap_before_and_its_time_do()
    {
        var car = After(
            (0, On(1, 89.5)),
            (0.5, On(2, 0.25)),
            (90, On(2)),
            (90.5, On(3, 60)));

        car.CrossedAt(1)!.Value.ShouldBe(0.25 + 90.003, 0.001);
    }

    [Fact]
    public void The_time_that_comes_late_also_says_when_the_lap_ended()
    {
        var car = After(
            (0, On(1, 89.5)),
            (0.5, On(2, 0.25)),
            (90, On(2)),
            (90.5, On(3, 60) with { PreviousLapTime = On(2).PreviousLapTime }),
            (90.6, On(3, 60)));

        car.CrossedAt(1)!.Value.ShouldBe(0.25 + 90.003, 0.001);
    }

    [Fact]
    public void Laps_that_nobody_saw_have_no_times()
    {
        var car = After((0, On(3)), (300, On(6, 0.1)));

        car.Entry.GridPosition.ShouldBeNull();
        car.Laps.Select(lap => lap.LapNumber).ShouldBe([2, 3, 4, 5]);
        car.Laps.ShouldAllBe(lap => lap.CrossedAtUtc == null);
        // The game still has the times of the last one before.
        car.Laps.Select(lap => lap.LapTimeMs).ShouldBe([90_003, null, null, 90_006]);
    }

    [Fact]
    public void Whether_a_lap_was_valid_is_not_known_from_an_earlier_one()
    {
        var car = After((0, On(3) with { CurrentLapValid = false }), (300, On(6, 0.1)));

        car.Laps[^1].IsValid.ShouldBeNull();
    }

    [Fact]
    public void A_car_that_completes_no_lap_has_still_done_those_from_before()
    {
        var car = After((0, On(9) with { BestLapTime = Ms(88_000), BestSectorTimes = [null, Ms(88_000)] }), (10, On(9, 50)));

        car.Laps.ShouldHaveSingleItem().LapNumber.ShouldBe(8);
        car.Entry.CompletedLaps.ShouldBe(8);
        // Nothing else says how fast it was.
        car.Entry.EarlierBestLapTimeMs.ShouldBe(88_000);
        car.Entry.EarlierBestSectorTimesMs.ShouldBe([null, 88_000]);
    }

    [Fact]
    public void A_car_that_finished_still_has_when_its_status_goes_away()
    {
        var car = After(
            (0, On(5)),
            (0.5, On(6, 0.1) with { FinishStatus = DriverFinishStatus.Finished }),
            (1, On(6) with { FinishStatus = DriverFinishStatus.Unavailable }));

        car.Entry.FinishStatus.ShouldBe(DriverFinishStatus.Finished);
    }

    [Fact]
    public void A_car_that_stands_on_the_line_crossed_it_when_it_was_first_there()
    {
        var car = After(
            (10, On(1, place: 1)),
            (10.5, On(2, place: 0) with { CurrentLapTime = null }));

        car.CrossedAt(0).ShouldBe(10);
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
            (0.5 + late, On(late > 0 ? 6 : 5, 0.1) with { FinishStatus = late > 0 ? DriverFinishStatus.Finished : DriverFinishStatus.None }),
            (1.5, finished with { CurrentLapTime = Ms(100) }),
            (80, finished with { InPitLane = true }),
            (95, finished with { CompletedLaps = 6, Position = 2 }));

        car.Entry.FinishStatus.ShouldBe(DriverFinishStatus.Finished);
        car.Laps.Select(lap => lap.LapNumber).ShouldBe([4, 5]);
        car.Entry.Position.ShouldBe(2);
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

        car.PitVisits.ShouldBe(
        [
            new PitVisit { EntryNumber = 4, EnteredAtUtc = Start.AddSeconds(1), InLap = 7, OutLap = 8, Seconds = 3, Stopped = true },
            new PitVisit { EntryNumber = 4, EnteredAtUtc = Start.AddSeconds(5), InLap = 8, OutLap = 8, Seconds = 1, Stopped = false },
        ]);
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
            (0, On(5)),
            (1, InPits(5)),
            (2, On(6)),
            (3, On(6) with { FinishStatus = DriverFinishStatus.DidNotFinish }),
            (4, On(1) with { Position = 5 }));

        (car.Entry.GridPosition, car.Entry.CompletedLaps).ShouldBe((5, 0));
        car.Entry.EarlierBestLapTimeMs.ShouldBeNull();
        car.Entry.FirstSeenAtUtc.ShouldBe(Start.AddSeconds(4));
    }

    /// <summary>The standings can come ten times a second, and then one can fall between the two.</summary>
    [Theory]
    [InlineData(true, 0.2)]
    [InlineData(false, 0.2)]
    // Nothing was seen for a while, but it is still the same lap.
    [InlineData(false, 5)]
    public void Times_that_come_a_moment_after_the_line_are_those_of_the_lap(bool stillThoseOfTheLapBefore, double at)
    {
        var late = On(3) with
        {
            PreviousLapTime = stillThoseOfTheLapBefore ? On(2).PreviousLapTime : null,
            PreviousSectorTimes = stillThoseOfTheLapBefore ? On(2).PreviousSectorTimes : [],
        };

        var car = After((0, On(2)), (0.1, late), (at, On(3)), (at + 0.1, On(3) with { PreviousLapTime = null }));

        car.Laps.Select(lap => (lap.LapNumber, lap.LapTimeMs)).ShouldBe([(1, 90_002), (2, 90_003)]);
        car.Laps[1].SectorTimesMs[^1].ShouldBe(90_003);
    }

    [Fact]
    public void Times_that_were_there_at_the_line_stay()
    {
        After((0, On(2)), (0.1, On(3)), (0.2, On(3) with { PreviousLapTime = null }))
            .Laps[^1].LapTimeMs.ShouldBe(90_003);
    }

    [Fact]
    public void Times_that_come_a_moment_after_the_car_was_first_seen_are_those_of_the_lap_before()
    {
        After((0, On(5) with { PreviousLapTime = null }), (0.1, On(5) with { CompletedLaps = null }), (0.2, On(5)))
            .Laps.ShouldHaveSingleItem().LapTimeMs.ShouldBe(90_005);
    }

    [Fact]
    public void The_sectors_of_a_lap_without_a_time_are_kept()
    {
        var noTime = On(3) with { PreviousLapTime = null, PreviousSectorTimes = [Ms(30_000), Ms(60_000), null] };

        var lap = After((0, On(2)), (0.1, noTime), (0.2, noTime with { PreviousSectorTimes = [] })).Laps[^1];

        lap.LapTimeMs.ShouldBeNull();
        lap.SectorTimesMs.ShouldBe([30_000, 60_000, null]);

        // There are as many as the track has, also when none is known.
        After((0, On(2)), (0.1, noTime with { PreviousSectorTimes = [null, null, null] })).Laps[^1].SectorTimesMs.ShouldBe([null, null, null]);
    }

    [Fact]
    public void Two_laps_of_the_same_time_are_two_laps_and_one_without_a_time_is_one()
    {
        var same = On(3) with { PreviousLapTime = On(2).PreviousLapTime };

        After((0, On(2)), (0.1, same), (1.2, same)).Laps.Select(lap => lap.LapTimeMs).ShouldBe([90_002, 90_002]);
        After((0, On(2)), (0.1, On(3) with { PreviousLapTime = null })).Laps.Select(lap => lap.LapTimeMs).ShouldBe([90_002, null]);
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
