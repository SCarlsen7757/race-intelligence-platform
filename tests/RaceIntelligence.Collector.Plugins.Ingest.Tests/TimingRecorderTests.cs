using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests;

public sealed class TimingRecorderTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly SessionInfo Session = SessionInfoFactory.Create();

    private static DriverStanding Driver(string name, string? account = null) => new()
    {
        DisplayName = name,
        SimDriverId = account ?? (name == "Me" ? Session.SimDriverId : name),
        SimCarId = "car-1",
    };

    private static SessionStandings Standings(double seconds, params DriverStanding[] drivers) => new()
    {
        RecordingId = Session.RecordingId,
        CapturedAtUtc = Start.AddSeconds(seconds),
        SimulationTime = seconds,
        Drivers = drivers,
    };

    [Fact]
    public void Ten_standings_a_second_are_stored_twice_a_second()
    {
        var recorder = new TimingRecorder(Session);

        var stored = Enumerable.Range(0, 101)
            // They never come exactly on time.
            .Select(i => recorder.Add(Standings(100 + i * 0.1 + (i % 3 - 1) * 0.004)))
            .OfType<SessionTiming>()
            .ToList();

        stored.Count.ShouldBe(21);
        stored.Select(timing => timing.Snapshot.SnapshotNumber).ShouldBe(Enumerable.Range(0, 21));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    public void Without_a_clock_in_the_game_the_time_of_day_decides(double? clock)
    {
        var recorder = new TimingRecorder(Session);

        Enumerable.Range(0, 11)
            .Select(i => recorder.Add(Standings(i * 0.1) with { SimulationTime = clock }))
            .Count(timing => timing is not null)
            .ShouldBe(3);
    }

    /// <summary>While the player watches another car, the game gives no time.</summary>
    [Fact]
    public void A_clock_that_is_gone_for_a_while_changes_nothing()
    {
        var recorder = new TimingRecorder(Session);

        var stored = Enumerable.Range(0, 301)
            .Select(i => Standings(700 + i * 0.1, Driver("Anna")) with { SimulationTime = i is > 100 and <= 200 ? null : 700 + i * 0.1 })
            .Select(recorder.Add)
            .OfType<SessionTiming>()
            .ToList();

        // Twice a second for 30 seconds, and at most one more at each change.
        stored.Count.ShouldBeInRange(61, 63);
        stored.Select(timing => timing.Snapshot.SnapshotNumber).ShouldBe(Enumerable.Range(0, stored.Count));
        stored.Select(timing => timing.Snapshot.CapturedAtUtc).ShouldBeInOrder();
        stored.SelectMany(timing => timing.Entries).Select(entry => entry.EntryNumber).Distinct().ShouldHaveSingleItem();
        stored.Count(timing => timing.Snapshot.SimulationTime is null).ShouldBeInRange(19, 21);
    }

    /// <summary>A pause is no racing time, also when the game gives no clock to see it by.</summary>
    [Fact]
    public void A_lap_is_timed_over_a_clock_that_is_gone_and_a_pause()
    {
        var recorder = new TimingRecorder(Session);
        var laps = new List<TimedLap>();
        // Laps end after 5, 25 and 45 seconds. The game gives no time from 10 to 30, with a pause of a minute after 20.
        for (var i = 0; i <= 500; i++)
        {
            var at = i * 0.1;
            var (done, since) = at < 5 ? (0, 0) : at < 25 ? (1, 5) : at < 45 ? (2, 25) : (3, 45);
            var anna = Driver("Anna") with { CompletedLaps = done, CurrentLapTime = TimeSpan.FromSeconds(at - since) };
            double? clock = at is > 10 and < 30 ? null : 700 + at;
            laps.AddRange(recorder.Add(Standings(700 + at + (at > 20 ? 60 : 0), anna) with { SimulationTime = clock })?.Laps ?? []);
        }

        laps.Select(lap => lap.LapNumber).ShouldBe([1, 2, 3]);
        (laps[1].GameSeconds!.Value - laps[0].GameSeconds!.Value).ShouldBe(20, 2.2);
        (laps[2].GameSeconds!.Value - laps[1].GameSeconds!.Value).ShouldBe(20, 0.3);
    }

    [Fact]
    public void A_paused_game_stores_nothing_and_a_clock_that_starts_over_goes_on()
    {
        var recorder = new TimingRecorder(Session);
        recorder.Add(Standings(100)).ShouldNotBeNull();

        for (var i = 1; i < 100; i++)
        {
            recorder.Add(Standings(100) with { CapturedAtUtc = Start.AddSeconds(100 + i) }).ShouldBeNull();
        }

        recorder.Add(Standings(2)).ShouldNotBeNull();
        recorder.Add(Standings(2.1)).ShouldBeNull();
    }

    [Fact]
    public void The_last_standings_are_stored_also_when_they_come_too_soon()
    {
        var recorder = new TimingRecorder(Session);
        recorder.Finish().ShouldBeNull();
        recorder.Add(Standings(100));
        recorder.Finish().ShouldBeNull();

        recorder.Add(Standings(100.1, Driver("Anna") with { FinishStatus = DriverFinishStatus.Finished }));

        var last = recorder.Finish().ShouldNotBeNull();
        last.Snapshot.SnapshotNumber.ShouldBe(1);
        last.Snapshot.Cars.ShouldHaveSingleItem().FinishStatus.ShouldBe(DriverFinishStatus.Finished);
        recorder.Finish().ShouldBeNull();
    }

    [Fact]
    public void Everybody_keeps_their_number_and_another_car_gets_a_new_one()
    {
        var recorder = new TimingRecorder(Session);
        int[] Numbers(double at, params DriverStanding[] drivers) =>
            [.. recorder.Add(Standings(at, drivers))!.Snapshot.Cars.Select(car => car.EntryNumber)];

        Numbers(1, Driver("Anna"), Driver("Bo")).ShouldBe([1, 2]);
        Numbers(2, Driver("Bo"), Driver("Anna")).ShouldBe([2, 1]);
        Numbers(3, Driver("Carl")).ShouldBe([3]);
        // Somebody who comes back is the same driver, also with a new name.
        Numbers(4, Driver("Bo the second", "Bo")).ShouldBe([2]);
        Numbers(5, Driver("Bo") with { SimCarId = "car-2" }).ShouldBe([4]);
        // A namesake is somebody else.
        Numbers(6, Driver("Anna", "account-1"), Driver("Anna")).ShouldBe([5, 1]);
    }

    [Fact]
    public void Somebody_who_begins_again_is_one_new_car()
    {
        var recorder = new TimingRecorder(Session);
        SessionTiming At(double at, int laps) => recorder.Add(Standings(at, Driver("Eve") with { CompletedLaps = laps }))!;

        At(1, 5).Snapshot.Cars.Single().EntryNumber.ShouldBe(1);
        At(2, 0).Entries.Select(entry => (entry.EntryNumber, entry.StartedAgain)).ShouldBe([(1, true), (2, false)]);
        At(3, 0).Snapshot.Cars.Single().EntryNumber.ShouldBe(2);
    }

    [Theory]
    [InlineData("sim-driver-4711", true)]
    [InlineData("somebody-else", false)]
    public void The_car_the_telemetry_comes_from_has_a_number_that_the_server_knows(string account, bool own) =>
        (new TimingRecorder(Session).Add(Standings(1, Driver("Anna", account)))!
            .Entries.ShouldHaveSingleItem().EntryNumber == SessionEntry.Own).ShouldBe(own);

    [Fact]
    public void A_lap_that_ends_between_two_that_are_stored_comes_with_the_next()
    {
        var recorder = new TimingRecorder(Session);
        DriverStanding Anna(int laps) => Driver("Anna") with
        {
            CompletedLaps = laps,
            CurrentLapTime = TimeSpan.FromSeconds(0.05),
            PreviousLapTime = TimeSpan.FromSeconds(90 + laps),
            InPitLane = false,
        };

        recorder.Add(Standings(100, Anna(4)))!.Laps.ShouldBeEmpty();
        recorder.Add(Standings(100.1, Anna(5))).ShouldBeNull();
        // Its times could still change for a second.
        recorder.Add(Standings(100.6, Anna(5)))!.Laps.ShouldHaveSingleItem().LapNumber.ShouldBe(4);
        recorder.Add(Standings(100.7, Anna(5))).ShouldBeNull();
        // Gone, so nothing more comes. The lap still needs to say whose it is.
        recorder.Add(Standings(100.8)).ShouldBeNull();
        var timing = recorder.Add(Standings(101.1))!;

        timing.Snapshot.Cars.ShouldBeEmpty();
        timing.Entries.ShouldHaveSingleItem().CompletedLaps.ShouldBe(5);
        var lap = timing.Laps.ShouldHaveSingleItem();
        (lap.EntryNumber, lap.LapNumber, lap.LapTimeMs).ShouldBe((1, 5, 95_000));
        lap.CrossedAtUtc!.Value.ShouldBe(Start.AddSeconds(100.05), TimeSpan.FromMilliseconds(1));

        // The queue was full.
        recorder.PutBack(timing);
        recorder.Add(Standings(102))!.Laps.ShouldBe([lap]);
        timing = recorder.Add(Standings(102.5))!;
        timing.Laps.ShouldBeEmpty();

        // Full again, and nothing comes after it.
        recorder.PutBack(timing with { Laps = [lap] });
        recorder.Finish()!.Laps.ShouldBe([lap]);
        recorder.Finish().ShouldBeNull();
    }

    [Fact]
    public void A_lap_that_still_waits_for_its_time_when_the_session_ends_is_not_lost()
    {
        var recorder = new TimingRecorder(Session);
        recorder.Add(Standings(100, Driver("Anna") with { CompletedLaps = 0 }));
        recorder.Add(Standings(100.5, Driver("Anna") with { CompletedLaps = 1 }, Driver("Bo")))!.Laps.ShouldBeEmpty();

        var last = recorder.Finish()!;

        last.IsLast.ShouldBeTrue();
        last.Laps.ShouldHaveSingleItem().LapNumber.ShouldBe(1);
        // The server refuses a car without its driver.
        last.Entries.Select(entry => entry.EntryNumber).ShouldBe(last.Snapshot.Cars.Select(car => car.EntryNumber));
    }

    [Fact]
    public void Somebody_who_retires_and_leaves_between_two_that_are_stored_has_retired()
    {
        var recorder = new TimingRecorder(Session);
        recorder.Add(Standings(100, Driver("Anna")));
        recorder.Add(Standings(100.1, Driver("Anna") with { FinishStatus = DriverFinishStatus.DidNotFinish })).ShouldBeNull();

        recorder.Add(Standings(100.5))!.Entries.ShouldHaveSingleItem().FinishStatus.ShouldBe(DriverFinishStatus.DidNotFinish);
        recorder.Add(Standings(101))!.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void A_request_has_the_last_that_is_known_of_everybody()
    {
        var recorder = new TimingRecorder(Session);
        SessionTiming At(double seconds, int position) =>
            recorder.Add(Standings(seconds, Driver("Anna") with { Position = position }, Driver("Me")))!;

        TimingRecorder.ToRequest(Session.RecordingId, [At(1, 9), At(2, 8)])
            .Entries.Select(entry => (entry.EntryNumber, entry.Position)).ShouldBe([(0, null), (1, 8)]);
    }

    [Fact]
    public void Everybody_is_sent_with_their_id()
    {
        var timing = new TimingRecorder(Session).Add(
            Standings(1, Driver("Anna", "account-1"), Driver("Computer", "ai:Computer:7") with { IsComputer = true }, Driver("Me")))!;

        TimingRecorder.ToRequest(Session.RecordingId, [timing]).Entries.Select(entry => (entry.DisplayName, entry.SimDriverId, entry.IsComputer))
            .ShouldBe([("Me", Session.SimDriverId, false), ("Anna", "account-1", false), ("Computer", "ai:Computer:7", true)]);
    }

    /// <summary>A new field in the standings must be stored, or added to those that are left out.</summary>
    [Fact]
    public void Everything_else_about_a_car_is_stored()
    {
        string[] leftOut =
        [
            // These are in the laps.
            nameof(DriverStanding.PreviousLapTime), nameof(DriverStanding.PreviousSectorTimes),
            nameof(DriverStanding.BestLapTime), nameof(DriverStanding.BestSectorTimes),
        ];
        var stored = typeof(TimingCar).GetProperties().Concat(typeof(SessionEntry).GetProperties())
            .Select(property => property.Name)
            .ToHashSet();

        typeof(DriverStanding).GetProperties()
            .Select(property => property.Name)
            .Where(name => !stored.Contains(name) && !stored.Contains(name + "Ms"))
            .ShouldBe(leftOut, ignoreOrder: true);
    }

    [Fact]
    public void Each_value_ends_up_in_its_own_field()
    {
        var ms = 0;
        TimeSpan Next() => TimeSpan.FromMilliseconds(++ms * 1000.5);
        var driver = Driver("Anna") with
        {
            IsComputer = true,
            CarNumber = 1,
            SimCarClassId = "class-1",
            SimManufacturerId = "maker-1",
            Position = 2,
            PositionInClass = 3,
            CompletedLaps = 4,
            TrackPositionFraction = 0.5f,
            Sector = 6,
            CurrentLapTime = Next(),
            PreviousLapTime = Next(),
            BestLapTime = Next(),
            CurrentLapValid = true,
            CurrentSectorTimes = [Next(), null],
            PreviousSectorTimes = [Next(), Next()],
            BestSectorTimes = [null, Next()],
            GapToCarAhead = Next(),
            GapToCarBehind = Next(),
            InPitLane = false,
            PitLaneState = PitLaneState.Entering,
            PitStopStatus = PitStopStatus.Served,
            PitStopCount = 7,
            FinishStatus = DriverFinishStatus.DidNotFinish,
            PenaltyCount = 8,
        };

        var timing = new TimingRecorder(Session).Add(Standings(12.5, driver) with
        {
            SecondsRemaining = 600,
            RaceLength = new RaceLength { Laps = 20, DurationSeconds = 1200, Unit = RaceLengthUnit.Time },
            PitWindow = new PitWindow { Status = PitWindowStatus.Open, Start = 5, End = 15, Unit = PitWindowUnit.Minutes },
            Sectors = [new TrackSector { Start = 0, Yellow = false }, new TrackSector { Yellow = true }],
        })!;

        timing.Entries.ShouldHaveSingleItem().ShouldBeEquivalentTo(new SessionEntry
        {
            EntryNumber = 1,
            DisplayName = "Anna",
            SimDriverId = "Anna",
            IsComputer = true,
            CarNumber = 1,
            SimCarId = "car-1",
            SimCarClassId = "class-1",
            SimManufacturerId = "maker-1",
            LastSeenAtUtc = Start.AddSeconds(12.5),
            Position = 2,
            PositionInClass = 3,
            CompletedLaps = 4,
            FinishStatus = DriverFinishStatus.DidNotFinish,
            EarlierBestLapTimeMs = 3001.5f,
            EarlierBestSectorTimesMs = [null, 7003.5f],
            FirstSeenAtUtc = Start.AddSeconds(12.5),
        });
        timing.Snapshot.ShouldBeEquivalentTo(new TimingSnapshot
        {
            SnapshotNumber = 0,
            CapturedAtUtc = Start.AddSeconds(12.5),
            SimulationTime = 12.5,
            SecondsRemaining = 600,
            RaceLengthLaps = 20,
            RaceLengthSeconds = 1200,
            RaceLengthUnit = RaceLengthUnit.Time,
            PitWindowStatus = PitWindowStatus.Open,
            PitWindowStart = 5,
            PitWindowEnd = 15,
            PitWindowUnit = PitWindowUnit.Minutes,
            SectorStarts = [0, null],
            SectorYellows = [false, true],
            Cars =
            [
                new TimingCar
                {
                    EntryNumber = 1,
                    Position = 2,
                    PositionInClass = 3,
                    CompletedLaps = 4,
                    TrackPositionFraction = 0.5f,
                    Sector = 6,
                    CurrentLapTimeMs = 1000.5f,
                    CurrentLapValid = true,
                    CurrentSectorTimesMs = [4002, null],
                    GapToCarAheadMs = 8004,
                    GapToCarBehindMs = 9004.5f,
                    InPitLane = false,
                    PitLaneState = PitLaneState.Entering,
                    PitStopStatus = PitStopStatus.Served,
                    PitStopCount = 7,
                    FinishStatus = DriverFinishStatus.DidNotFinish,
                    PenaltyCount = 8,
                },
            ],
        });
    }

    [Fact]
    public void A_clock_that_is_not_a_number_is_not_stored()
    {
        var snapshot = new TimingRecorder(SessionInfoFactory.Create()).Add(new SessionStandings
        {
            RecordingId = Guid.CreateVersion7(),
            CapturedAtUtc = Start,
            SimulationTime = double.NaN,
            SecondsRemaining = double.PositiveInfinity,
            Drivers = [],
        })!.Snapshot;

        snapshot.SimulationTime.ShouldBeNull();
        snapshot.SecondsRemaining.ShouldBeNull();
    }

    [Fact]
    public void A_driver_who_is_there_twice_does_not_stop_the_others()
    {
        var timing = new TimingRecorder(SessionInfoFactory.Create()).Add(new SessionStandings
        {
            RecordingId = Guid.CreateVersion7(),
            CapturedAtUtc = Start,
            Drivers = [.. new[] { "Guest", "Guest", "Anna" }.Select(name => Driver(name))],
        })!;

        timing.Entries.Select(entry => entry.DisplayName).ShouldBe(["Guest", "Anna"]);
        timing.Snapshot.Cars.Select(car => car.EntryNumber).ShouldBe([1, 2]);
    }
}
