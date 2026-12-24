using MessagePack;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests;

public sealed class TimingRecorderTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly SessionInfo Session = SessionInfoFactory.Create() with { SimSlotId = 7 };

    private static DriverStanding Driver(string name, int slot, string? account = null) => new()
    {
        DisplayName = name,
        SlotId = slot,
        SimDriverId = account,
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

        recorder.Add(Standings(100.1, Driver("Anna", 1) with { FinishStatus = DriverFinishStatus.Finished }));

        var last = recorder.Finish().ShouldNotBeNull();
        last.Snapshot.SnapshotNumber.ShouldBe(1);
        last.Snapshot.Cars.ShouldHaveSingleItem().FinishStatus.ShouldBe(DriverFinishStatus.Finished);
        recorder.Finish().ShouldBeNull();
    }

    [Fact]
    public void Everybody_keeps_their_number_and_a_slot_that_is_given_to_another_gets_a_new_one()
    {
        var recorder = new TimingRecorder(Session);
        int[] Numbers(double at, params DriverStanding[] drivers) =>
            [.. recorder.Add(Standings(at, drivers))!.Snapshot.Cars.Select(car => car.EntryNumber)];

        Numbers(1, Driver("Anna", 1), Driver("Bo", 2)).ShouldBe([0, 1]);
        Numbers(2, Driver("Bo", 2), Driver("Anna", 1)).ShouldBe([1, 0]);
        Numbers(3, Driver("Anna", 1), Driver("Carl", 2)).ShouldBe([0, 2]);

        // Online, somebody who comes back is the same driver, whatever slot they get.
        Numbers(4, Driver("Dina", 4, "account-4")).ShouldBe([3]);
        Numbers(5, Driver("Dina", 5, "account-4")).ShouldBe([3]);
        Numbers(6, Driver("Dina", 5, "account-4") with { SimCarId = "car-2" }).ShouldBe([4]);
    }

    [Theory]
    [InlineData("sim-driver-4711", 1, true)]
    [InlineData("somebody-else", 7, false)]
    [InlineData(null, 7, true)]
    [InlineData(null, 1, false)]
    public void The_car_the_telemetry_comes_from_is_marked(string? account, int slot, bool local) =>
        new TimingRecorder(Session).Add(Standings(1, Driver("Anna", slot, account)))!
            .Entries.ShouldHaveSingleItem().IsLocal.ShouldBe(local);

    [Fact]
    public void No_account_id_leaves_this_computer()
    {
        var timing = new TimingRecorder(Session).Add(
            Standings(1, Driver("Anna", 1, "account-1"), Driver("Me", 7, Session.SimDriverId)) with
            {
                LocalSimDriverId = Session.SimDriverId,
            })!;

        var body = MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(
            new TimingBatchRequest(SchemaVersion.Current, Session.RecordingId, timing.Entries, [timing.Snapshot]),
            TelemetryMessagePackOptions.Default));

        body.ShouldContain("Anna");
        body.ShouldNotContain("account-1");
        body.ShouldNotContain(Session.SimDriverId!);
    }

    /// <summary>A new field in the standings must be stored, or added to the two that are left out.</summary>
    [Fact]
    public void Everything_else_about_a_car_is_stored()
    {
        string[] leftOut = [nameof(DriverStanding.SimDriverId), nameof(DriverStanding.SlotId)];
        var stored = typeof(TimingCar).GetProperties().Concat(typeof(TimingEntry).GetProperties())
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
        var driver = Driver("Anna", 1) with
        {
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

        timing.Entries.ShouldHaveSingleItem().ShouldBe(new TimingEntry
        {
            EntryNumber = 0,
            IsLocal = false,
            DisplayName = "Anna",
            CarNumber = 1,
            SimCarId = "car-1",
            SimCarClassId = "class-1",
            SimManufacturerId = "maker-1",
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
                    EntryNumber = 0,
                    Position = 2,
                    PositionInClass = 3,
                    CompletedLaps = 4,
                    TrackPositionFraction = 0.5f,
                    Sector = 6,
                    CurrentLapTimeMs = 1000.5f,
                    PreviousLapTimeMs = 2001,
                    BestLapTimeMs = 3001.5f,
                    CurrentLapValid = true,
                    CurrentSectorTimesMs = [4002, null],
                    PreviousSectorTimesMs = [5002.5f, 6003],
                    BestSectorTimesMs = [null, 7003.5f],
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
    public void Two_cars_that_nothing_tells_apart_do_not_stop_the_others()
    {
        var timing = new TimingRecorder(SessionInfoFactory.Create()).Add(new SessionStandings
        {
            RecordingId = Guid.CreateVersion7(),
            CapturedAtUtc = Start,
            Drivers = [.. new[] { "Guest", "Guest", "Anna" }.Select(name => new DriverStanding { DisplayName = name })],
        })!;

        timing.Entries.Select(entry => entry.DisplayName).ShouldBe(["Guest", "Anna"]);
        timing.Snapshot.Cars.Select(car => car.EntryNumber).ShouldBe([0, 1]);
    }
}
