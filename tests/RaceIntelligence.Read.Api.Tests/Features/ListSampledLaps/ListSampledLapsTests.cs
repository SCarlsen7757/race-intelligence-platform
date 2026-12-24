using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.ListSampledLaps;

[Collection(ReadAppCollection.Name)]
public sealed class ListSampledLapsTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task the_sampled_lap_list_names_only_laps_that_have_telemetry()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();

        // A lap row with no samples, and two laps with samples but no lap row. These lists diverge
        // in practice — a lap row is written when a lap completes, samples arrive throughout — and
        // a picker offering laps to chart wants the sampled one.
        await seed.LapAsync(id, 1);
        await seed.TelemetryAsync(id, lapNumber: 4, count: 3, startSequence: 0);
        await seed.TelemetryAsync(id, lapNumber: 2, count: 3, startSequence: 50);

        var laps = await fixture.ReadClient.GetFromJsonAsync<List<int>>(
            $"/api/v1/recordings/{id}/telemetry/laps");

        laps.ShouldNotBeNull();
        laps.ShouldBe([2, 4]);
    }

    [Fact]
    public async Task sampled_laps_for_an_unknown_session_are_a_404()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        using var response = await fixture.ReadClient.GetAsync(
            $"/api/v1/recordings/{Guid.CreateVersion7()}/telemetry/laps", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
