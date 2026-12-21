using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Integration;

[Collection(AspireAppCollection.Name)]
public sealed class IdentityAccessTests(AspireAppFixture fixture)
{
    /// <summary>
    /// The registry holds the only unrebuildable state in the platform, so an unauthenticated write
    /// reaching it would matter more here than anywhere else.
    /// </summary>
    [Fact]
    public async Task Every_endpoint_refuses_a_request_with_no_key()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");

        var person = $"/api/v1/people/{Guid.CreateVersion7()}";
        HttpRequestMessage[] requests = [
            new(HttpMethod.Get, "/api/v1/people"),
            new(HttpMethod.Get, person),
            new(HttpMethod.Post, "/api/v1/people") { Content = JsonContent.Create(new { displayName = "No key" }) },
            new(HttpMethod.Get, "/api/v1/aliases?simKey=test"),
            new(HttpMethod.Post, $"{person}/aliases") { Content = JsonContent.Create(new { simKey = "test", simDriverId = "42" }) },
            new(HttpMethod.Delete, $"{person}/aliases/test/42"),
        ];

        foreach (var request in requests)
        {
            using (request)
            {
                using var response = await fixture.IdentityClient.SendAsync(request, TestContext.Current.CancellationToken);
                response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, request.ToString());
            }
        }
    }
}
