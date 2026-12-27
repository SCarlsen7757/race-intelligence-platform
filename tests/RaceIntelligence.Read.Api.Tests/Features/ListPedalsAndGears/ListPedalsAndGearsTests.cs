using System.Net;
using System.Text.Json;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.ListPedalsAndGears;

[Collection(ReadAppCollection.Name)]
public sealed class ListPedalsAndGearsTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task Every_lap_has_its_counts()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 4);

        var lap = (await fixture.ReadClient.GetFromJsonAsync<JsonElement>($"/api/v1/recordings/{id}/pedals-and-gears?pressed=5&full=95"))
            .EnumerateArray().ShouldHaveSingleItem();

        lap.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["lapNumber", "withPedals", "fullThrottle", "braking", "noPedals", "bothPedals", "gears"]);
        lap.GetProperty("withPedals").GetInt32().ShouldBe(4);
        lap.GetProperty("gears").EnumerateArray().Sum(gear => gear.GetInt32()).ShouldBe(4);
    }

    [Fact]
    public async Task The_limits_have_to_be_given_and_the_recording_known()
    {
        var url = $"/api/v1/recordings/{Guid.NewGuid()}/pedals-and-gears";

        using var unlimited = await fixture.ReadClient.GetAsync(url);
        unlimited.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var unknown = await fixture.ReadClient.GetAsync($"{url}?pressed=5&full=95");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
