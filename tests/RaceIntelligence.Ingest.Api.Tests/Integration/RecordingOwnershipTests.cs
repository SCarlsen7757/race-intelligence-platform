using System.Net;
using RaceIntelligence.Ingest.Api.Tests.Support;
using RaceIntelligence.Ingest.Contracts;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Integration;

/// <summary>What one driver's key may do, and that it stops at their own sessions.</summary>
[Collection(AspireAppCollection.Name)]
public sealed class RecordingOwnershipTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task Another_drivers_key_cannot_touch_a_session()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");
        var intruder = await fixture.AddDriverAsync();
        var session = DtoFactory.RecordingCreateRequest();
        using var created = await fixture.PostAsync("/api/v1/recordings", session);
        created.StatusCode.ShouldBe(HttpStatusCode.OK);
        var path = $"/api/v1/recordings/{session.RecordingId}";

        (await StatusAsync(HttpMethod.Post, "/api/v1/recordings", session)).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(HttpMethod.Patch, path, new RecordingUpdateRequest(SchemaVersion.Current, DateTimeOffset.UtcNow)))
            .ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(HttpMethod.Post, $"{path}/laps", new LapCompletedRequest(SchemaVersion.Current, 1, null, true, null)))
            .ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(HttpMethod.Post, $"{path}/telemetry:batch", new { })).ShouldBe(HttpStatusCode.Forbidden);

        await using var db = await fixture.OpenDatabaseAsync();
        (await IngestTestRequests.CountAsync(db,
            "SELECT count(*) FROM recordings r WHERE id = @id AND ended_at IS NULL AND NOT EXISTS (SELECT 1 FROM laps WHERE recording_id = r.id)",
            ("id", session.RecordingId))).ShouldBe(1);

        async Task<HttpStatusCode> StatusAsync<T>(HttpMethod method, string url, T body)
        {
            using var response = await fixture.SendAsync(method, url, body, intruder);
            return response.StatusCode;
        }
    }

    [Fact]
    public async Task A_driver_without_permission_for_this_simulator_is_refused()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");
        var key = await fixture.AddDriverAsync(mayUpload: false);

        using var response = await fixture.PostAsync("/api/v1/recordings", DtoFactory.RecordingCreateRequest(), key);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("driven-by-owner", false)]
    [InlineData("driven-by-a-friend", true)]
    public async Task A_session_is_marked_when_it_was_driven_with_another_account(string reported, bool marked)
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");
        // Unique, because an account can be linked to one driver only.
        var account = Guid.NewGuid().ToString("N");
        var key = await fixture.AddDriverAsync(account: account);
        var session = DtoFactory.RecordingCreateRequest() with { SimDriverId = marked ? reported : account };

        using var response = await fixture.PostAsync("/api/v1/recordings", session, key);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var db = await fixture.OpenDatabaseAsync();
        (await IngestTestRequests.CountAsync(db,
            "SELECT count(*) FROM recordings WHERE id = @id AND driver_mismatch = @marked",
            ("id", session.RecordingId), ("marked", marked))).ShouldBe(1);
    }
}
