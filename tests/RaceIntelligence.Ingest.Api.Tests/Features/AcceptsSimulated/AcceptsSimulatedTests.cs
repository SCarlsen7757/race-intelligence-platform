using System.Net;
using System.Net.Http.Json;
using RaceIntelligence.Core.Games;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.AcceptsSimulated;

public sealed class AcceptsSimulatedTests
{
    /// <summary>A server for tests says so. Any other one stores only what somebody has driven.</summary>
    [Theory]
    [InlineData(false, HttpStatusCode.Forbidden)]
    [InlineData(true, HttpStatusCode.NoContent)]
    public async Task Simulated_sessions_are_refused_unless_they_are_allowed(bool allowed, HttpStatusCode expected)
    {
        await using var app = await CollectorKeyMiddlewareTests.StartAsync(withKeys: true, allowed);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add(CollectorKeyFormat.HeaderName, DtoFactory.GameKey);

        using var answer = await client.GetAsync("/api/v1/simulated", TestContext.Current.CancellationToken);
        answer.StatusCode.ShouldBe(expected);

        var request = DtoFactory.RecordingCreateRequest();
        request = request with { GameVersion = request.GameVersion with { ConnectorVersion = GameVersionIdentity.SimulatorConnector } };
        using var created = await client.PostAsJsonAsync("/api/v1/recordings", request, TestContext.Current.CancellationToken);
        created.StatusCode.ShouldBe(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
    }
}
