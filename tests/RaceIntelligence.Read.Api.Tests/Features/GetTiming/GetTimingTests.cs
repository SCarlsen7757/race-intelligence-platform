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
        var id = await seed.SessionAsync();
        TimingEntry[] entries =
        [
            new() { EntryNumber = 0, IsLocal = true, DisplayName = "Me", CarNumber = 7, SimCarClassId = "1703" },
            new() { EntryNumber = 1, IsLocal = false, DisplayName = "Anna" },
        ];
        // They are not stored in order.
        await seed.TimingAsync(id, entries, [.. new[] { 2, 0, 1 }.Select(number => new TimingSnapshot
        {
            SnapshotNumber = number,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            SimulationTime = 100 + number * 0.5,
            Cars = [.. entries.Select(entry => new TimingCar
            {
                EntryNumber = entry.EntryNumber,
                Position = 2 - entry.EntryNumber,
                CompletedLaps = number == 2 ? 1 : 0,
                CurrentLapTimeMs = number == 2 ? 250 : 91_000,
                PreviousLapTimeMs = number == 2 ? 91_500.5f : null,
                PreviousSectorTimesMs = number == 2 ? [30_000, null, 91_500.5f] : [],
                CurrentLapValid = entry.IsLocal,
                InPitLane = entry.EntryNumber == number,
                PitLaneState = PitLaneState.Stopped,
                FinishStatus = number == 2 ? DriverFinishStatus.Finished : DriverFinishStatus.None,
            })],
        })]);

        var cars = (await fixture.ReadClient.GetFromJsonAsync<CarTiming[]>($"/api/v1/sessions/{id}/timing", ct))!;

        cars.Select(car => car.DisplayName).ShouldBe(["Me", "Anna"]);
        cars[0].ShouldBe(cars[0] with
        {
            IsLocal = true, CarNumber = 7, SimCarClassId = "1703", Position = 2, GridPosition = 2, FinishStatus = DriverFinishStatus.Finished,
        });
        var lap = cars[0].Laps.ShouldHaveSingleItem();
        (lap.LapNumber, lap.CrossedAt, lap.LapTimeMs, lap.IsValid).ShouldBe((1, 0.75, 91_500.5f, true));
        lap.SectorMs.ShouldBe([30_000, null, 91_500.5f]);
        cars[1].Laps.ShouldHaveSingleItem().IsValid.ShouldBe(false);
        cars[1].PitVisits.ShouldBe([new PitVisit(1, 2, 0.5, true)]);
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
