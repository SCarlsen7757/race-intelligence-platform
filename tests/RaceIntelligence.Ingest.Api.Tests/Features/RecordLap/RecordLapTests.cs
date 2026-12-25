using System.Net;
using System.Text.Json;
using RaceIntelligence.Ingest.Api.Tests.Support;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.RecordLap;

[Collection(AspireAppCollection.Name)]
public sealed class RecordLapTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task Concurrent_lap_submissions_preserve_the_analysis_score()
    {
        var session = DtoFactory.RecordingCreateRequest();
        (await fixture.PostAsync("/api/v1/recordings", session)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var path = $"/api/v1/recordings/{session.RecordingId}/laps";
        var lap = new LapCompletedRequest(SchemaVersion.Current, 1, null, true, Details: null);
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => fixture.PostAsync(path, lap)));
        foreach (var response in responses)
        {
            using (response)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK);
            }
        }

        await using var db = await fixture.OpenDatabaseAsync();
        var key = ("id", (object?)session.RecordingId);
        (await IngestTestRequests.CountAsync(db, "SELECT count(*) FROM laps WHERE recording_id = @id", key)).ShouldBe(1);
        await IngestTestRequests.ScalarAsync(db, "UPDATE laps SET quality_score = 0.75 WHERE recording_id = @id RETURNING quality_score", key);
        using var updated = await fixture.PostAsync(path, lap with { Details = RaceRoomDetails.ToJson(new RaceRoomLapDetails(2f)), IsValid = false });
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await IngestTestRequests.CountAsync(db, """
            SELECT count(*) FROM laps WHERE recording_id = @id AND quality_score = 0.75
            AND fuel_used = 2 AND NOT is_valid
            """, key)).ShouldBe(1);
    }

    [Fact]
    public async Task Recording_a_lap_for_an_unknown_session_returns_404()
    {
        var lap = new LapCompletedRequest(SchemaVersion.Current, 1, TimeSpan.FromMinutes(1.5), true, Details: null);

        var response = await fixture.PostAsync($"/api/v1/recordings/{Guid.CreateVersion7()}/laps", lap);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Recording_the_same_lap_number_twice_upserts_rather_than_duplicates()
    {
        var session = DtoFactory.RecordingCreateRequest();
        (await fixture.PostAsync("/api/v1/recordings", session)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var lap = new LapCompletedRequest(SchemaVersion.Current, 1, TimeSpan.FromMinutes(1.5), true, Details: null);
        var firstLap = await fixture.PostAsync($"/api/v1/recordings/{session.RecordingId}/laps", lap);
        firstLap.StatusCode.ShouldBe(HttpStatusCode.OK);

        var updatedLap = lap with { LapTime = TimeSpan.FromMinutes(1.4) };
        var secondLap = await fixture.PostAsync($"/api/v1/recordings/{session.RecordingId}/laps", updatedLap);
        secondLap.StatusCode.ShouldBe(HttpStatusCode.OK, "re-submitting the same lap number must upsert, not error");

        await using var db = await fixture.OpenDatabaseAsync();
        (await IngestTestRequests.ScalarAsync(
            db, "SELECT count(*) || ' ' || max(lap_time) FROM laps WHERE recording_id = @id", ("id", session.RecordingId)))
            .ShouldBe("1 00:01:24");
    }

    [Fact]
    public async Task Details_the_simulator_cannot_read_are_a_400()
    {
        var session = DtoFactory.RecordingCreateRequest();
        (await fixture.PostAsync("/api/v1/recordings", session)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var lap = new LapCompletedRequest(SchemaVersion.Current, 1, null, true, JsonElement.Parse("""{"fuelUsed":"lots"}"""));

        using var response = await fixture.PostAsync($"/api/v1/recordings/{session.RecordingId}/laps", lap);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("fuelUsed");
    }
}
