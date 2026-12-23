using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Ingest.Api.Tests.Support;
using RaceIntelligence.Ingest.Contracts;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.UpdateSession;

[Collection(AspireAppCollection.Name)]
public sealed class UpdateSessionTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task Ending_a_session_leaves_its_details_alone()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");

        var session = DtoFactory.SessionCreateRequest() with { Details = JsonElement.Parse("""{"gameMode":3}""") };
        using var created = await fixture.PostAsync("/api/v1/sessions", session);
        created.StatusCode.ShouldBe(HttpStatusCode.OK);

        var end = session.StartedAtUtc.AddMinutes(1);
        using var ended = await PatchAsync(session.SessionId, new(SchemaVersion.Current, end));
        ended.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var db = await fixture.OpenDatabaseAsync();
        var count = await IngestTestRequests.CountAsync(db,
            "SELECT count(*) FROM sessions WHERE id = @id AND ended_at = @endTime AND details ->> 'gameMode' = '3'",
            ("id", session.SessionId), ("endTime", end));
        count.ShouldBe(1);
    }

    [Fact]
    public async Task Patching_an_unknown_session_returns_404()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Aspire app unavailable.");
        }

        var update = new SessionUpdateRequest(SchemaVersion.Current, DateTimeOffset.UtcNow);

        using var response = await PatchAsync(Guid.CreateVersion7(), update);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> PatchAsync(Guid id, SessionUpdateRequest update)
    {
        using var message = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/sessions/{id}")
        {
            Content = JsonContent.Create(update),
        };
        message.Headers.Add("X-Api-Key", AspireAppFixture.ApiKey);
        return await fixture.ApiClient.SendAsync(message, TestContext.Current.CancellationToken);
    }
}
