using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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
        using var response = await client.PostAsync("/api/v1/recordings", body, TestContext.Current.CancellationToken);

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
            "/api/v1/recordings", DtoFactory.RecordingCreateRequest(), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    /// <summary>It would start, and tell every driver that they may not upload this simulator.</summary>
    [Fact]
    public async Task Without_a_simulator_to_store_the_server_does_not_start() =>
        (await Should.ThrowAsync<OptionsValidationException>(() => StartAsync(withKeys: true, gameKey: "")))
            .Message.ShouldContain("Ingest:GameKey");

    internal static async Task<WebApplication> StartAsync(bool withKeys, bool allowSimulated = false, string gameKey = "raceroom")
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["Ingest:GameKey"] = gameKey;
        builder.Configuration["Ingest:AllowSimulated"] = allowSimulated ? "true" : null;
        builder.Services.AddSingleton<ICollectorKeys, FakeKeys>();
        builder.Services.AddSingleton<IRecordingWriter, NoSessions>();
        builder.Services.AddSingleton<ILapWriter>(_ => throw new NotSupportedException());
        builder.Services.AddSingleton<ITelemetryWriter<Sample>>(_ => throw new NotSupportedException());
        builder.Services.AddIngestApiOptions(builder.Configuration);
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

    private sealed class NoSessions : IRecordingWriter
    {
        public Task<CreateRecordingResult> CreateAsync(SessionInfo session, int schemaVersion, RecordingUploader uploader, CancellationToken ct) =>
            Task.FromResult<CreateRecordingResult>(new RecordingCreated());

        public Task<Guid?> FindUploaderAsync(Guid recordingId, CancellationToken ct) => throw new NotSupportedException();

        public Task<bool> UpdateAsync(Guid recordingId, RecordingUpdate update, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed record Sample(Guid RecordingId, long SequenceNumber, DateTimeOffset Timestamp) : ITelemetrySample;
}
