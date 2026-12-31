using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests;

/// <summary>A 304 that is only found out after reading everything would save the network and not the database.</summary>
public sealed class KeptAnswersReadNothingTests
{
    [Theory]
    [InlineData("telemetry?lap=1&channels=speed")]
    [InlineData("telemetry?lap=1&channels=speed&every=2")]
    [InlineData("telemetry/trend?channels=speed")]
    public async Task The_samples_are_not_read_for_an_answer_that_the_browser_has(string query)
    {
        var samples = new CountsReads();
        await using var app = await StartAsync(samples);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var path = $"/api/v1/recordings/{Guid.NewGuid()}/{query}";

        using var first = await client.GetAsync(path);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        samples.Reads.ShouldBe(1);

        client.DefaultRequestHeaders.IfNoneMatch.Add(first.Headers.ETag.ShouldNotBeNull());
        using var again = await client.GetAsync(path);
        again.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        samples.Reads.ShouldBe(1);
    }

    private static async Task<WebApplication> StartAsync(ITelemetryReader samples)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(samples);
        builder.Services.AddSingleton<IRecordingReader, AnyRecording>();
        builder.Services.AddSingleton<ISessionReader>(_ => throw new NotSupportedException());
        builder.Services.AddSingleton<ITimingReader>(_ => throw new NotSupportedException());
        var app = builder.Build();
        app.MapReadFeatures();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private sealed class AnyRecording : IRecordingReader
    {
        public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => Task.FromResult(true);

        public Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid recordingId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class CountsReads : ITelemetryReader
    {
        public int Reads { get; private set; }

        public IReadOnlyList<string>? ResolveChannelNames(string name) => [name];

        public bool IsNumber(string channel) => true;

        public Task<long> CountStoredSamplesAsync(Guid recordingId, IReadOnlyList<int>? lapNumbers, CancellationToken ct) => Task.FromResult(20L);

        public Task<ReadLapsResult> ReadLapsAsync(
            Guid recordingId, IReadOnlyList<int> lapNumbers, IReadOnlyList<string> channels, int maxSamplesPerLap, CancellationToken ct)
        {
            Reads++;
            return Task.FromResult<ReadLapsResult>(new LapsRead([]));
        }

        public Task<ReadSomeOfLapsResult> ReadSomeOfLapsAsync(
            Guid recordingId, IReadOnlyList<int> lapNumbers, IReadOnlyList<string> channels, int every, int maxSamples, CancellationToken ct)
        {
            Reads++;
            return Task.FromResult<ReadSomeOfLapsResult>(new LapsRead([]));
        }

        public Task<RecordingTrend> ReadTrendAsync(
            Guid recordingId, IReadOnlyList<string> channels, IReadOnlyList<string> highest, int steps, CancellationToken ct)
        {
            Reads++;
            return Task.FromResult(new RecordingTrend([], new Dictionary<string, IReadOnlyList<object?>>()));
        }

        public Task<IReadOnlyList<int>> ListSampledLapNumbersAsync(Guid recordingId, CancellationToken ct) => throw new NotSupportedException();
    }
}
