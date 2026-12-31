using System.Net;
using System.Net.Http.Headers;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests;

/// <summary>What a browser has kept is not sent twice, and is never too old.</summary>
[Collection(ReadAppCollection.Name)]
public sealed class KeptAnswersTests(ReadAppFixture fixture)
{
    [Theory]
    [InlineData("telemetry?lap=2,1&channels=speed")]
    [InlineData("telemetry?lap=1,2&channels=speed&every=2")]
    [InlineData("telemetry/trend?channels=fuelLeft&highest=speed")]
    [InlineData("pedals-and-gears?pressed=5&full=95")]
    public async Task An_answer_is_only_sent_again_when_it_is_another_one(string query)
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 20);
        await seed.TelemetryAsync(id, lapNumber: 2, count: 20, startSequence: 20);
        var path = $"/api/v1/recordings/{id}/{query}";

        using var first = await GetAsync(path);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-cache");
        first.Headers.Vary.ShouldBe(["Accept-Encoding"]);
        var tag = first.Headers.ETag.ShouldNotBeNull();

        using var again = await GetAsync(path, tag);
        again.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        again.Headers.ETag.ShouldBe(tag);
        again.Headers.Vary.ShouldBe(["Accept-Encoding"]);
        (await again.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();

        // The end of a recording changes no sample.
        await fixture.ExecuteAsync("UPDATE recordings SET ended_at = now() WHERE id = $1", id);
        using var ended = await GetAsync(path, tag);
        ended.StatusCode.ShouldBe(HttpStatusCode.NotModified);

        // As after an outage: later than that end, and with the clock of a PC that was put back.
        await seed.TelemetryAsync(id, lapNumber: 2, count: 1, startSequence: -500);
        using var more = await GetAsync(path, tag);
        more.StatusCode.ShouldBe(HttpStatusCode.OK);
        more.Headers.ETag.ShouldNotBeNull().ShouldNotBe(tag);
        (await more.Content.ReadAsStringAsync()).ShouldNotBe(await first.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("telemetry?lap=1&channels=speed")]
    [InlineData("telemetry?lap=1&channels=speed&every=2")]
    [InlineData("telemetry/trend?channels=speed")]
    [InlineData("telemetry/trend?highest=speed")]
    public async Task One_value_that_was_changed_is_seen(string query)
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 20);
        var path = $"/api/v1/recordings/{id}/{query}";
        using var first = await GetAsync(path);

        // As many samples as before, and one that is also read with `every`.
        await fixture.ExecuteAsync("UPDATE telemetry_samples SET speed = 123.456 WHERE recording_id = $1 AND sequence_number = 10", id);
        using var again = await GetAsync(path, first.Headers.ETag);

        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await again.Content.ReadAsStringAsync()).ShouldContain("123.456");
    }

    [Fact]
    public async Task A_lap_that_is_done_is_kept_while_the_next_one_is_driven_and_when_the_session_is_joined()
    {
        var seed = new Seed(fixture);
        var session = await seed.SessionAsync();
        var id = await seed.JoinAsync(session);
        await seed.TelemetryAsync(id, lapNumber: 1, count: 20);
        var path = $"/api/v1/recordings/{id}/telemetry?lap=1&channels=speed";
        using var first = await GetAsync(path);

        await seed.TelemetryAsync(id, lapNumber: 2, count: 20, startSequence: 20);
        await seed.LapAsync(id, 1);
        using var again = await GetAsync(path, first.Headers.ETag);

        again.StatusCode.ShouldBe(HttpStatusCode.NotModified);
    }

    [Fact]
    public async Task What_is_no_answer_is_not_kept()
    {
        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.TelemetryAsync(id, lapNumber: 1, count: 20);
        using var kept = await GetAsync($"/api/v1/recordings/{id}/telemetry?lap=1&channels=speed");
        var tag = kept.Headers.ETag.ShouldNotBeNull();

        foreach (var (path, status) in new[]
        {
            ($"{id}/telemetry?lap=1,2&channels=speed", HttpStatusCode.NotFound),
            ($"{id}/telemetry?lap=1&channels=nothing", HttpStatusCode.BadRequest),
            ($"{id}/telemetry/trend?channels=nothing", HttpStatusCode.BadRequest),
            ($"{Guid.NewGuid()}/telemetry?lap=1&channels=speed", HttpStatusCode.NotFound),
            ($"{Guid.NewGuid()}/telemetry/trend?channels=speed", HttpStatusCode.NotFound),
            ($"{Guid.NewGuid()}/pedals-and-gears?pressed=5&full=95", HttpStatusCode.NotFound),
        })
        {
            using var response = await GetAsync($"/api/v1/recordings/{path}", tag);
            response.StatusCode.ShouldBe(status, path);
            response.Headers.ETag.ShouldBeNull(path);
        }
    }

    [Theory]
    [InlineData("sessions/{0}")]
    [InlineData("sessions/{0}/timing")]
    [InlineData("recordings/{0}/laps")]
    public async Task What_is_small_has_no_tag(string path)
    {
        var id = await new Seed(fixture).SessionAsync();

        using var response = await GetAsync("/api/v1/" + string.Format(null, path, id));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.ETag.ShouldBeNull();
    }

    private async Task<HttpResponseMessage> GetAsync(string path, EntityTagHeaderValue? known = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (known is not null)
        {
            request.Headers.IfNoneMatch.Add(known);
        }

        return await fixture.ReadClient.SendAsync(request);
    }
}
