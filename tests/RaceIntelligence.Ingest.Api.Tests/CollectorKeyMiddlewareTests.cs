using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RaceIntelligence.Core.Games;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Ingest.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests;

/// <summary>
/// The status decides what a collector does: after a 401 or 403 it gives the session up, after a
/// 503 it keeps the data and tries again.
/// </summary>
public sealed class CollectorKeyMiddlewareTests
{
    [Theory]
    [InlineData("refused", HttpStatusCode.Unauthorized)]
    [InlineData("other-sim", HttpStatusCode.Forbidden)]
    [InlineData("unavailable", HttpStatusCode.ServiceUnavailable)]
    public async Task A_key_that_does_not_pass_is_answered_before_the_body_is_looked_at(string key, HttpStatusCode expected)
    {
        await using var app = await StartAsync(withKeys: true);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add(CollectorKeyFormat.HeaderName, key);

        // Not a session at all, which would be a 400 if anything had read it.
        using var body = new StringContent("{", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/api/v1/sessions", body, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(expected);
        (response.Headers.RetryAfter is not null).ShouldBe(expected is HttpStatusCode.ServiceUnavailable);
    }

    /// <summary>A host that forgets the check must not be open to everyone.</summary>
    [Fact]
    public async Task Without_the_key_check_nothing_is_stored()
    {
        await using var app = await StartAsync(withKeys: false);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using var response = await client.PostAsJsonAsync(
            "/api/v1/sessions", DtoFactory.SessionCreateRequest(), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    /// <summary>A server for tests says so. Any other one stores only what somebody has driven.</summary>
    [Theory]
    [InlineData(false, HttpStatusCode.Forbidden)]
    [InlineData(true, HttpStatusCode.NoContent)]
    public async Task Simulated_sessions_are_refused_unless_they_are_allowed(bool allowed, HttpStatusCode expected)
    {
        await using var app = await StartAsync(withKeys: true, allowed);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add(CollectorKeyFormat.HeaderName, DtoFactory.GameKey);

        using var answer = await client.GetAsync("/api/v1/simulated", TestContext.Current.CancellationToken);
        answer.StatusCode.ShouldBe(expected);

        var request = DtoFactory.SessionCreateRequest();
        request = request with { GameVersion = request.GameVersion with { ConnectorVersion = GameVersionIdentity.SimulatorConnector } };
        using var created = await client.PostAsJsonAsync("/api/v1/sessions", request, TestContext.Current.CancellationToken);
        created.StatusCode.ShouldBe(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
    }

    private static async Task<WebApplication> StartAsync(bool withKeys, bool allowSimulated = false)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["Ingest:GameKey"] = "raceroom";
        builder.Configuration["Ingest:AllowSimulated"] = allowSimulated ? "true" : null;
        builder.Services.AddSingleton<ICollectorKeys, FakeKeys>();
        builder.Services.AddSingleton<ISessionWriter, NoSessions>();
        builder.Services.AddSingleton<ILapWriter>(_ => throw new NotSupportedException());
        builder.Services.AddSingleton<ITelemetryWriter<Sample>>(_ => throw new NotSupportedException());
        var app = builder.Build();
        if (withKeys)
        {
            app.UseCollectorKeys();
        }

        app.MapIngestFeatures<Sample>();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private sealed class FakeKeys : ICollectorKeys
    {
        public ValueTask<KeyCheck> CheckAsync(string? key, CancellationToken ct) => new(key switch
        {
            "refused" => new KeyRefused(),
            "unavailable" => new KeyCheckUnavailable(),
            _ => new KeyAllowed(new(Guid.NewGuid(), Guid.NewGuid(), "Driver", "Test", [key ?? ""], [])),
        });
    }

    private sealed class NoSessions : ISessionWriter
    {
        public Task<CreateSessionResult> CreateAsync(SessionInfo session, int schemaVersion, SessionUploader uploader, CancellationToken ct) =>
            Task.FromResult<CreateSessionResult>(new SessionCreated());

        public Task<Guid?> FindUploaderAsync(Guid sessionId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> UpdateAsync(Guid sessionId, SessionUpdate update, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed record Sample(Guid SessionId, long SequenceNumber, DateTimeOffset Timestamp) : ITelemetrySample;
}
