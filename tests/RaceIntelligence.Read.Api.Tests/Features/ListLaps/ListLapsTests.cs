using RaceIntelligence.RaceRoom.Telemetry;
using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Read.Api.Features.ListLaps;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.ListLaps;

[Collection(ReadAppCollection.Name)]
public sealed class ListLapsTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task laps_come_back_in_lap_order_with_their_times_in_milliseconds()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();

        // Posted out of order on purpose: the ordering must come from the query, not from the order
        // the rows happened to be written in.
        await seed.LapAsync(id, 3, TimeSpan.FromSeconds(91.5));
        await seed.LapAsync(id, 1, TimeSpan.FromSeconds(93.25));
        await seed.LapAsync(id, 2, TimeSpan.FromSeconds(92));

        var laps = await fixture.ReadClient.GetFromJsonAsync<List<LapResponse>>($"/api/v1/recordings/{id}/laps");

        laps.ShouldNotBeNull();
        laps.Select(l => l.LapNumber).ShouldBe([1, 2, 3]);
        laps[0].LapTimeMs.ShouldNotBeNull().ShouldBe(93_250, tolerance: 1);
        laps[1].LapTimeMs.ShouldNotBeNull().ShouldBe(92_000, tolerance: 1);
        RaceRoomDetails.FromJson<RaceRoomLapDetails>(laps[0].Details).ShouldBe(new RaceRoomLapDetails(Seed.FuelUsed));
    }

    [Fact]
    public async Task laps_for_an_unknown_session_are_a_404_not_an_empty_list()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{Guid.CreateVersion7()}/laps");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
