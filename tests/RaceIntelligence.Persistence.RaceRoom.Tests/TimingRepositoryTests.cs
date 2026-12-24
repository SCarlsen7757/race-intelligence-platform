using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class TimingRepositoryTests(PostgresFixture fixture)
{
    private static TimingEntry Entry(int number) => new()
    {
        EntryNumber = number,
        IsLocal = number == 1,
        DisplayName = $"Driver {number}",
        CarNumber = 40 + number,
        SimCarId = "car",
        SimCarClassId = "class",
        SimManufacturerId = "maker",
    };

    /// <summary>Another value in every field, so that two that are swapped do not look the same.</summary>
    private static TimingSnapshot Snapshot(int number, params int[] entries) => new()
    {
        SnapshotNumber = number,
        CapturedAtUtc = new DateTimeOffset(2026, 12, 24, 12, 0, number, TimeSpan.Zero),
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
            PreviousLapTimeMs = 12.5f,
            BestLapTimeMs = 13.5f,
            CurrentLapValid = false,
            CurrentSectorTimesMs = [14.5f, null, null],
            PreviousSectorTimesMs = [15.5f, 16.5f, 17.5f],
            BestSectorTimesMs = [],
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

    private async Task<int> WriteAsync(Guid recording, TimingEntry[] entries, params TimingSnapshot[] snapshots)
    {
        await using var db = fixture.CreateContext();
        return await new TimingRepository(db).WriteAsync(recording, entries, snapshots, TestContext.Current.CancellationToken);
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
        (await timing.ListEntriesAsync(session, ct)).ShouldBe([Entry(0), Entry(1), Entry(2)]);
        (await timing.ReadAsync(session, from: 0, limit: 10, ct))
            .ShouldBeEquivalentTo(new List<TimingSnapshot> { Snapshot(0, 0, 1), Snapshot(1, 0, 1), Snapshot(2, 1, 2) });
        (await timing.ReadAsync(session, from: 1, limit: 1, ct))
            .ShouldBeEquivalentTo(new List<TimingSnapshot> { Snapshot(1, 0, 1) });
        (await timing.ReadAsync(other, from: 0, limit: 10, ct)).ShouldHaveSingleItem().Cars.ShouldHaveSingleItem();
    }
}
