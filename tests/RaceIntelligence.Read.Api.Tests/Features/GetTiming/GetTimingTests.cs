using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Features.GetTiming;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.GetTiming;

[Collection(ReadAppCollection.Name)]
public sealed class GetTimingTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task Everybodys_laps_come_back()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var ct = TestContext.Current.CancellationToken;
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync(playerName: "Me");
        var start = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        SessionEntry[] entries =
        [
            new()
            {
                EntryNumber = 0, DisplayName = "Me", SimDriverId = "timing-Me", CarNumber = 7, SimCarClassId = "1703", LastSeenAtUtc = start, Position = 2,
                PositionInClass = 1, GridPosition = 3, CompletedLaps = 1, FinishStatus = DriverFinishStatus.Finished,
            },
            new() { EntryNumber = 1, DisplayName = "Anna", SimDriverId = "timing-Anna", LastSeenAtUtc = start, CompletedLaps = 1 },
        ];
        await seed.LapAsync(id, 1, TimeSpan.FromMilliseconds(91_500));
        await seed.TimingAsync(
            id,
            entries,
            // They are not stored in order.
            [.. new[] { 1, 0 }.Select(number => new TimingSnapshot
            {
                SnapshotNumber = number,
                CapturedAtUtc = start.AddSeconds(number * 0.5),
                Cars = [.. entries.Select(entry => new TimingCar { EntryNumber = entry.EntryNumber })],
            })],
            [.. entries.Select(entry => new TimedLap
            {
                EntryNumber = entry.EntryNumber,
                LapNumber = 1,
                CrossedAtUtc = start.AddSeconds(9),
                // The game was paused.
                GameSeconds = 0.75,
                Position = 4,
                LapTimeMs = 92_000.5f,
                SectorTimesMs = [30_000, null, 92_000.5f],
                IsValid = false,
            })],
            [new() { EntryNumber = 1, EnteredAtUtc = start, InLap = 1, OutLap = 2, Seconds = 0.5, Stopped = true }]);

        var cars = (await fixture.ReadClient.GetFromJsonAsync<CarTiming[]>($"/api/v1/sessions/{id}/timing", ct))!;

        cars.Select(car => car.DisplayName).ShouldBe(["Me", "Anna"]);
        cars[0].ShouldBe(cars[0] with
        {
            CarNumber = 7, SimCarClassId = "1703", Position = 2, PositionInClass = 1, GridPosition = 3,
            CompletedLaps = 1, FinishStatus = DriverFinishStatus.Finished,
        });
        cars[0].RecordingIds.ShouldBe([id]);
        var own = cars[0].Laps.ShouldHaveSingleItem();
        (own.LapNumber, own.CrossedAt, own.Position, own.LapTimeMs, own.IsValid).ShouldBe((1, 0.75, 4, 91_500, true));
        own.SectorMs.ShouldBe([30_000, null, 92_000.5f]);
        cars[1].RecordingIds.ShouldBeEmpty();
        cars[1].Laps.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            lap => lap.LapTimeMs.ShouldBe(92_000.5f),
            lap => lap.IsValid.ShouldBe(false));
        cars[1].PitVisits.ShouldBe([new PitVisitTiming(1, 2, 0.5, true)]);
    }

    [Fact]
    public async Task A_session_without_timing_has_no_cars_and_an_unknown_one_is_not_found()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var ct = TestContext.Current.CancellationToken;

        var id = await new Seed(fixture).SessionAsync();
        (await fixture.ReadClient.GetFromJsonAsync<CarTiming[]>($"/api/v1/sessions/{id}/timing", ct)).ShouldBeEmpty();

        using var unknown = await fixture.ReadClient.GetAsync($"/api/v1/sessions/{Guid.CreateVersion7()}/timing", ct);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
