using System.Text.Json;
using System.Net;
using RaceIntelligence.Ingest.Api.Tests.Support;
using RaceIntelligence.Ingest.Contracts;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.UpdateRecording;

[Collection(AspireAppCollection.Name)]
public sealed class UpdateRecordingTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task Ending_a_session_leaves_its_details_alone()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");

        var session = DtoFactory.RecordingCreateRequest() with { Details = JsonElement.Parse("""{"gameMode":3}""") };
        using var created = await fixture.PostAsync("/api/v1/recordings", session);
        created.StatusCode.ShouldBe(HttpStatusCode.OK);

        var end = session.StartedAtUtc.AddMinutes(1);
        using var ended = await PatchAsync(session.RecordingId, new(SchemaVersion.Current, end));
        ended.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var db = await fixture.OpenDatabaseAsync();
        var count = await IngestTestRequests.CountAsync(db,
            "SELECT count(*) FROM recordings WHERE id = @id AND ended_at = @endTime AND details ->> 'gameMode' = '3'",
            ("id", session.RecordingId), ("endTime", end));
        count.ShouldBe(1);
    }

    [Fact]
    public async Task Patching_an_unknown_session_returns_404()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Aspire app unavailable.");
        }

        var update = new RecordingUpdateRequest(SchemaVersion.Current, DateTimeOffset.UtcNow);

        using var response = await PatchAsync(Guid.CreateVersion7(), update);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private Task<HttpResponseMessage> PatchAsync(Guid id, RecordingUpdateRequest update) =>
        fixture.SendAsync(HttpMethod.Patch, $"/api/v1/recordings/{id}", update, AspireAppFixture.ApiKey);
}
