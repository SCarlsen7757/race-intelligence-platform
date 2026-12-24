using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Replay.RaceRoom.Tests.Support;

/// <summary>The real service with stored sessions of ten seconds, and without a hub to send them to.</summary>
public sealed class ReplayApp(string key = "key") : WebApplicationFactory<Program>
{
    public static readonly Guid WithoutTelemetry = Guid.NewGuid();
    public static readonly Guid Missing = Guid.NewGuid();
    public static readonly Guid StillDriven = Guid.NewGuid();

    public async Task<(int Status, JsonElement Body)> SendAsync(HttpMethod method, string path, object? body = null)
    {
        var ct = TestContext.Current.CancellationToken;
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await CreateClient().SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return ((int)response.StatusCode, text.Length == 0 ? default : JsonElement.Parse(text));
    }

    public Task<(int Status, JsonElement Body)> StartAsync(Guid sessionId) =>
        SendAsync(HttpMethod.Post, "/api/replays", new { sessionId });

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("ConnectionStrings:raceintel", "Host=nowhere.invalid")
        .UseSetting("Replay:Key", key)
        .UseSetting("Replay:HubUrl", "http://localhost:1/")
        .ConfigureTestServices(services => services
            .AddScoped<ISessionReader, Sessions>()
            .AddScoped<ITimingReader, Timing>()
            .AddScoped<IRecordingReader, Telemetry>());

    private sealed class Sessions : ISessionReader
    {
        public Task<StoredSession?> FindAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(id == Missing ? null : Recorded.Session(timing: true).Session with { SessionId = id });

        public Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid sessionId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LapInfo>>([]);

        public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<StoredSession>> ListAsync(
            int limit, SessionCursor? before, Guid? layoutId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Timing : ITimingReader
    {
        public Task<IReadOnlyList<TimingEntry>> ListEntriesAsync(Guid sessionId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TimingEntry>>([]);

        public Task<IReadOnlyList<TimingSnapshot>> ReadAsync(Guid sessionId, int from, int limit, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TimingSnapshot>>([]);

        public IAsyncEnumerable<TimingMoment> ReadMomentsAsync(Guid sessionId, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class Telemetry : IRecordingReader
    {
        public Task<(DateTimeOffset First, DateTimeOffset Last)?> FindSpanAsync(Guid sessionId, CancellationToken ct) =>
            Task.FromResult<(DateTimeOffset, DateTimeOffset)?>(
                sessionId == WithoutTelemetry ? null
                    : sessionId == StillDriven ? (DateTimeOffset.UtcNow.AddMinutes(-9), DateTimeOffset.UtcNow.AddMinutes(-1))
                    : (Recorded.At(0), Recorded.At(10)));

        public Task<IReadOnlyList<RaceRoomTelemetrySample>> ReadSamplesAsync(
            Guid sessionId, RaceRoomTelemetrySample? after, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RaceRoomTelemetrySample>>(
                after is null ? [.. Enumerable.Range(0, 11).Select(second => Recorded.Sample(second))] : []);

        public Task<IReadOnlyList<OperatingWindow>> ListOperatingWindowsAsync(Guid sessionId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OperatingWindow>>([]);
    }
}
