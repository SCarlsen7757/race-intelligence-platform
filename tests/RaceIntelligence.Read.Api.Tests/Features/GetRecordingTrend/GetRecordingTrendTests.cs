using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.GetRecordingTrend;

[Collection(ReadAppCollection.Name)]
public sealed class GetRecordingTrendTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task A_session_is_read_over_its_laps()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 3);
        await seed.TelemetryAsync(id, lapNumber: 2, count: 2, startSequence: 3);

        var trend = await fixture.ReadClient.GetFromJsonAsync<JsonElement>(
            $"/api/v1/recordings/{id}/telemetry/trend?channels=fuelLeft&highest=speed,brakeTempFl");

        // Fewer samples than there are steps, so all of them are here.
        trend.GetProperty("lapNumbers").EnumerateArray().Select(lap => lap.GetInt32()).ShouldBe([1, 1, 1, 2, 2]);
        var channels = trend.GetProperty("channels");
        channels.EnumerateObject().Select(channel => channel.Name).ShouldBe(["fuelLeft", "speed"]);
        channels.GetProperty("speed").EnumerateArray().Select(speed => speed.GetSingle())
            .ShouldBe(Enumerable.Range(0, 5).Select(i => Seed.SpeedFor(i)));
    }

    [Theory]
    [InlineData("channels=fuelLeft,camber_fl", "camber_fl")]
    [InlineData("highest=nothing", "nothing")]
    [InlineData("highest=absActive", "absActive")]
    [InlineData("channels=tyres&highest=tyreWearFl", "tyreWearFl")]
    public async Task What_cannot_be_read_is_refused_by_name(string query, string named)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var id = await new Seed(fixture).SessionAsync();

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{id}/telemetry/trend?{query}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain(named);
    }

    [Fact]
    public async Task An_unknown_session_is_not_found()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var response = await fixture.ReadClient.GetAsync($"/api/v1/recordings/{Guid.NewGuid()}/telemetry/trend?channels=fuelLeft");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
