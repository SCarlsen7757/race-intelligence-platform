using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Integration;

[Collection(AspireAppCollection.Name)]
public sealed class IngestAccessTests(AspireAppFixture fixture)
{
    [Fact]
    public async Task Missing_api_key_is_rejected_with_401()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Aspire app unavailable.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/recordings")
        {
            Content = JsonContent.Create(DtoFactory.RecordingCreateRequest()),
        };

        using var response = await fixture.ApiClient.SendAsync(message, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Wrong_api_key_is_rejected_with_401()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Aspire app unavailable.");
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/recordings")
        {
            Content = JsonContent.Create(DtoFactory.RecordingCreateRequest()),
        };
        message.Headers.Add("X-Api-Key", "not-the-right-key");

        using var response = await fixture.ApiClient.SendAsync(message, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Health_endpoint_is_reachable_without_an_api_key()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Aspire app unavailable.");
        }

        using var response = await fixture.ApiClient.GetAsync("/alive", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
