using System.Net;
using System.Text.Json;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.ListPedalsAndGears;

[Collection(ReadAppCollection.Name)]
public sealed class ListPedalsAndGearsTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task Every_lap_has_its_counts_with_the_limits_that_were_asked_for()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        // The throttle goes from 0 to 90 % and the brake is never used, in fourth gear.
        await seed.TelemetryAsync(id, lapNumber: 1, count: 10);

        var lap = (await fixture.ReadClient.GetFromJsonAsync<JsonElement>($"/api/v1/recordings/{id}/pedals-and-gears?pressed=30&full=60"))
            .EnumerateArray().ShouldHaveSingleItem();

        lap.GetRawText().ShouldBe(
            """{"lapNumber":1,"withPedals":10,"fullThrottle":3,"braking":0,"noPedals":4,"bothPedals":0,"gears":[0,0,0,10]}""");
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
