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
    public async Task Ending_a_session_preserves_extras_from_an_earlier_patch()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");

        var session = DtoFactory.SessionCreateRequest();
        using var created = await fixture.PostAsync("/api/v1/sessions", session);
        created.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var metadata = await PatchAsync(session.SessionId, new(SchemaVersion.Current, null, """{"mode":"race"}"""));
        metadata.StatusCode.ShouldBe(HttpStatusCode.OK);

        var end = session.StartedAtUtc.AddMinutes(1);
        using var ended = await PatchAsync(session.SessionId, new(SchemaVersion.Current, end, null));
        ended.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using var db = await fixture.OpenDatabaseAsync();
        var count = await IngestTestRequests.CountAsync(db,
            "SELECT count(*) FROM sessions WHERE id = @id AND ended_at = @endTime AND extras ->> 'mode' = 'race'",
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

        var update = new SessionUpdateRequest(SchemaVersion.Current, DateTimeOffset.UtcNow, null);

        using var response = await PatchAsync(Guid.CreateVersion7(), update);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Extras is the only JSON a patch still carries. Weather and setup used to be here and were
    /// removed: RaceRoom has no dynamic weather and no readable setup export, so both were NULL on
    /// every row ever written and always would have been (#109).
    /// </summary>
    [Fact]
    public async Task Malformed_json_on_patch_is_a_400_not_a_500()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Aspire app unavailable.");
        }

        var session = DtoFactory.SessionCreateRequest();
        (await fixture.PostAsync("/api/v1/sessions", session)).StatusCode.ShouldBe(HttpStatusCode.OK);

        const string Malformed = "{\"unterminated\": ";
        var update = new SessionUpdateRequest(SchemaVersion.Current, null, ExtrasJson: Malformed);

        using var response = await PatchAsync(session.SessionId, update);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "malformed client JSON is a client error, like every other rejection this endpoint makes");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .ShouldContain("extras", Case.Insensitive);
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
