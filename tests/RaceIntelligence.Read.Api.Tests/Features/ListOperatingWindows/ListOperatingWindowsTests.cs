using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.ListOperatingWindows;

[Collection(ReadAppCollection.Name)]
public sealed class ListOperatingWindowsTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task Every_wheel_and_compound_has_its_own_range()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 1, windows:
        [
            new(Corner.RearRight, Compound: 4, 90f, 70f, 110f, null, null, null),
        ]);

        var windows = await fixture.ReadClient.GetFromJsonAsync<JsonElement>($"/api/v1/recordings/{id}/operating-windows");

        windows.EnumerateArray().ShouldHaveSingleItem().GetRawText().ShouldBe(
            """{"corner":3,"compound":4,"tyreOptimalCelsius":90,"tyreColdCelsius":70,"tyreHotCelsius":110}""");
    }

    [Fact]
    public async Task An_unknown_session_is_not_found()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{Guid.NewGuid()}/operating-windows");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
