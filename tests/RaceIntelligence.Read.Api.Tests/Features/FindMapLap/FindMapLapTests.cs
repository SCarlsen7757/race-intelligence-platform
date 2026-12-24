using System.Net;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.FindMapLap;

[Collection(ReadAppCollection.Name)]
public sealed class FindMapLapTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task A_circuit_is_drawn_from_a_lap_with_positions()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 4, count: 400, hasPositions: true);
        await seed.LapAsync(id, 4);

        var answer = await fixture.ReadClient.GetStringAsync($"/api/v1/recordings/{id}/map-lap");

        answer.ShouldBe($$$"""{"lap":{"recordingId":"{{{id}}}","lapNumber":4}}""");
    }

    [Fact]
    public async Task An_unknown_session_is_not_found()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{Guid.NewGuid()}/map-lap");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
