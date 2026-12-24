using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class TimingRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static SessionEntry Entry(int number) => new()
    {
        EntryNumber = number,
        DisplayName = $"Driver {number}",
        CarNumber = 40 + number,
        SimCarId = "car",
        SimCarClassId = "class",
        SimManufacturerId = "maker",
        LastSeenAtUtc = Noon.AddSeconds(1),
        Position = 2,
        PositionInClass = 3,
        GridPosition = 4,
        CompletedLaps = 5,
        PitVisitCount = 6,
        FinishStatus = DriverFinishStatus.DidNotFinish,
        EarlierBestLapTimeMs = 7.5f,
        EarlierBestSectorTimesMs = [null, 8.5f],
        CountedFromUtc = Noon,
    };

    private static TimedLap Lap(int entry, int number) => new()
    {
        EntryNumber = entry,
        LapNumber = number,
        CrossedAtUtc = Noon.AddSeconds(number),
        Position = 2,
        LapTimeMs = 90_000.5f + number,
        SectorTimesMs = [30_000, null, 90_000.5f + number],
        IsValid = false,
    };

    private static PitVisit Visit(int entry, int number) =>
        new() { EntryNumber = entry, VisitNumber = number, InLap = 2, OutLap = 3, Seconds = 4.5, Stopped = true };

    /// <summary>Another value in every field, so that two that are swapped do not look the same.</summary>
    private static TimingSnapshot Snapshot(int number, params int[] entries) => new()
    {
        SnapshotNumber = number,
        CapturedAtUtc = Noon.AddSeconds(number),
        SimulationTime = 1.5 + number,
        SecondsRemaining = 2.5,
        RaceLengthLaps = 3,
        RaceLengthSeconds = 4.5,
        RaceLengthUnit = RaceLengthUnit.Time,
        PitWindowStatus = PitWindowStatus.Completed,
        PitWindowStart = 5,
        PitWindowEnd = 6,
        PitWindowUnit = PitWindowUnit.Laps,
        SectorStarts = [0, 0.3f, null],
        SectorYellows = [true, null, false],
        Cars = [.. entries.Select(entry => new TimingCar
        {
            EntryNumber = entry,
            Position = 7 + entry,
            PositionInClass = 8,
            CompletedLaps = 9,
            TrackPositionFraction = 0.1f,
            Sector = 10,
            CurrentLapTimeMs = 11.5f,
            CurrentLapValid = false,
            CurrentSectorTimesMs = [14.5f, null, null],
            GapToCarAheadMs = 18.5f,
            GapToCarBehindMs = 19.5f,
            InPitLane = true,
            PitLaneState = PitLaneState.Exiting,
            PitStopStatus = PitStopStatus.FourTyresUnserved,
            PitStopCount = 20,
            FinishStatus = DriverFinishStatus.Disqualified,
            PenaltyCount = 21,
        })],
    };

    private Task<int> WriteAsync(Guid recording, SessionEntry[] entries, params TimingSnapshot[] snapshots) =>
        WriteAsync(recording, new TimingBatch(entries, snapshots, [], []));

    private async Task<int> WriteAsync(Guid recording, TimingBatch batch)
    {
        await using var db = fixture.CreateContext();
        return await new TimingRepository(db).WriteAsync(recording, batch, TestContext.Current.CancellationToken);
    }

    private async Task RecordAsync(Guid recording, int lap, double? seconds, bool isValid = true)
    {
        await using var db = fixture.CreateContext();
        await new LapWriter(db).UpsertAsync(
            new LapInfo
            {
                RecordingId = recording,
                LapNumber = lap,
                LapTime = seconds is { } known ? TimeSpan.FromSeconds(known) : null,
                IsValid = isValid,
            },
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task What_is_stored_is_read_back_and_one_that_is_sent_twice_is_stored_once()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var recording = await SampleFactory.CreateRecordingAsync(db);
        var session = await SampleFactory.SessionOfAsync(db, recording);
        var ofAnotherSession = await SampleFactory.CreateRecordingAsync(db);
        var other = await SampleFactory.SessionOfAsync(db, ofAnotherSession);

        (await WriteAsync(recording, [Entry(0), Entry(1)], Snapshot(0, 0, 1), Snapshot(1, 0, 1))).ShouldBe(2);
        (await WriteAsync(recording, [Entry(0), Entry(1)], Snapshot(0, 0, 1), Snapshot(1, 0, 1))).ShouldBe(0);
        (await WriteAsync(recording, [Entry(1), Entry(2)], Snapshot(1, 0, 1), Snapshot(2, 1, 2))).ShouldBe(1);
        (await WriteAsync(ofAnotherSession, [Entry(0)], Snapshot(0, 0))).ShouldBe(1);

        var timing = new TimingRepository(db);
        var cars = await timing.ListCarsAsync(session, ct);
        cars.Select(car => car.Entry).ToList().ShouldBeEquivalentTo(new List<SessionEntry> { Entry(0), Entry(1), Entry(2) });
        cars.Select(car => car.HasTelemetry).ShouldBe([false, true, false]);
        (await timing.ReadAsync(session, from: 0, limit: 10, ct))
            .ShouldBeEquivalentTo(new List<TimingSnapshot> { Snapshot(0, 0, 1), Snapshot(1, 0, 1), Snapshot(2, 1, 2) });
        (await timing.ReadAsync(session, from: 1, limit: 1, ct))
            .ShouldBeEquivalentTo(new List<TimingSnapshot> { Snapshot(1, 0, 1) });
        (await timing.ReadAsync(other, from: 0, limit: 10, ct)).ShouldHaveSingleItem().Cars.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Laps_and_pit_visits_belong_to_their_car()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var recording = await SampleFactory.CreateRecordingAsync(db);
        var session = await SampleFactory.SessionOfAsync(db, recording);

        await WriteAsync(recording, new TimingBatch(
            [Entry(0), Entry(2)], [Snapshot(0, 0, 2)], [Lap(2, 2), Lap(0, 1), Lap(2, 1) with { LapTimeMs = 1 }, Lap(2, 1)], [Visit(2, 0)]));
        // More is known of one of them.
        await WriteAsync(recording, new TimingBatch([Entry(2)], [Snapshot(1, 2)], [Lap(2, 2) with { Position = 9 }], [Visit(2, 1)]));

        var cars = await new TimingRepository(db).ListCarsAsync(session, ct);
        cars.Select(car => car.Entry.EntryNumber).ShouldBe([0, 2], "the driver's own car was not in the timing");
        cars[0].Laps.ToList().ShouldBeEquivalentTo(new List<TimedLap> { Lap(0, 1) });
        cars[1].Laps.ToList().ShouldBeEquivalentTo(new List<TimedLap> { Lap(2, 1), Lap(2, 2) with { Position = 9 } });
        cars[1].PitVisits.ShouldBe([Visit(2, 0), Visit(2, 1)]);
    }

    [Fact]
    public async Task A_driver_who_starts_again_has_no_laps_or_stops_from_before()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var recording = await SampleFactory.CreateRecordingAsync(db);
        var session = await SampleFactory.SessionOfAsync(db, recording);

        await WriteAsync(recording, new TimingBatch(
            [Entry(0)], [Snapshot(0, 0)], [Lap(0, 1), Lap(0, 2), Lap(0, 3)], [Visit(0, 0), Visit(0, 1)]));
        await WriteAsync(recording, new TimingBatch(
            [Entry(0) with { CompletedLaps = 1, PitVisitCount = 1 }], [Snapshot(1, 0)],
            [Lap(0, 1) with { Position = 7 }], [Visit(0, 0) with { InLap = 1 }]));

        var car = (await new TimingRepository(db).ListCarsAsync(session, ct)).ShouldHaveSingleItem();
        car.Laps.ShouldHaveSingleItem().Position.ShouldBe(7);
        car.PitVisits.ShouldHaveSingleItem().InLap.ShouldBe(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_drivers_own_collector_decides_about_their_laps(bool timingFirst)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var recording = await SampleFactory.CreateRecordingAsync(db);
        var session = await SampleFactory.SessionOfAsync(db, recording);
        var timing = new TimingBatch([Entry(1), Entry(2)], [Snapshot(0, 1, 2)], [Lap(1, 1), Lap(1, 2), Lap(2, 1)], []);

        if (timingFirst)
        {
            await WriteAsync(recording, timing);
        }

        await RecordAsync(recording, 1, 91);
        // It missed the end of this one.
        await RecordAsync(recording, 2, null, isValid: false);
        if (!timingFirst)
        {
            await WriteAsync(recording, timing);
        }

        var cars = await new TimingRepository(db).ListCarsAsync(session, ct);
        cars.Single(car => car.HasTelemetry).Laps.ToList().ShouldBeEquivalentTo(new List<TimedLap>
        {
            Lap(1, 1) with { LapTimeMs = 91_000, IsValid = true },
            Lap(1, 2),
        });
        var own = await new RecordingReadRepository(db).ListLapsAsync(recording, ct);
        own.Select(lap => (lap.LapNumber, lap.LapTime?.TotalMilliseconds, lap.IsValid)).ShouldBe([(1, 91_000, true), (2, 90_002.5, false)]);
        var stored = (await new RecordingReadRepository(db).FindAsync(recording, ct)).ShouldNotBeNull();
        (stored.EntryNumber, stored.LapCount, stored.BestLapTime).ShouldBe((1, 2, TimeSpan.FromSeconds(91)));
    }

    [Fact]
    public async Task The_timing_and_the_drivers_own_collector_can_write_the_same_lap_at_the_same_time()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var recording = await SampleFactory.CreateRecordingAsync(db);
        var laps = Enumerable.Range(1, 40).ToList();

        await Task.WhenAll(laps.SelectMany(number => new[]
        {
            WriteAsync(recording, new TimingBatch([Entry(1)], [Snapshot(number, 1)], [Lap(1, number)], [])),
            RecordAsync(recording, number, 91),
        }));

        var own = await new RecordingReadRepository(db).ListLapsAsync(recording, TestContext.Current.CancellationToken);
        own.Select(lap => (lap.LapNumber, lap.LapTime?.TotalSeconds, lap.IsValid)).ShouldBe(laps.Select(number => (number, (double?)91, true)));
    }
}
