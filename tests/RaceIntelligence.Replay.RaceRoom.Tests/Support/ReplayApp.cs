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

    /// <summary>Two recordings of one session, by two drivers.</summary>
    public static readonly (Guid First, Guid Second) Together = (Guid.NewGuid(), Guid.NewGuid());

    /// <summary>The second has not joined yet.</summary>
    public bool IsAlone { get; set; }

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
            .AddScoped<ISessionReader>(_ => new Sessions(this))
            .AddScoped<IRecordingReader, Laps>()
            .AddScoped<ITimingReader, Timing>()
            .AddScoped<IPlaybackReader, Telemetry>());

    private sealed class Sessions(ReplayApp app) : ISessionReader
    {
        public Task<StoredSession?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(
            id == Missing ? null
                : id == Together.First || id == Together.Second
                    ? Recorded.Session(app.IsAlone
                        ? [Recorded.Stored(1, Together.First)]
                        : [Recorded.Stored(1, Together.First), Recorded.Stored(2, Together.Second, clockAhead: 5)]) with { SessionId = Together.First }
                    : Recorded.Session(Recorded.Stored(1, id)) with { SessionId = id });

        public Task<IReadOnlyList<StoredSession>> ListAsync(int limit, SessionCursor? before, Guid? layoutId, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<Guid?> FindIdAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Laps : IRecordingReader
    {
        public Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid recordingId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LapInfo>>([]);

        public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Timing : ITimingReader
    {
        public Task<IReadOnlyList<TimedCar>> ListCarsAsync(Guid sessionId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TimedCar>>([]);

        public Task<IReadOnlyList<TimingSnapshot>> ReadAsync(Guid sessionId, DateTimeOffset? after, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TimingSnapshot>>([]);
    }

    private sealed class Telemetry : IPlaybackReader
    {
        public Task<(DateTimeOffset First, DateTimeOffset Last)?> FindSpanAsync(Guid recordingId, CancellationToken ct) =>
            Task.FromResult<(DateTimeOffset, DateTimeOffset)?>(
                recordingId == WithoutTelemetry ? null
                    : recordingId == StillDriven ? (DateTimeOffset.UtcNow.AddMinutes(-9), DateTimeOffset.UtcNow.AddMinutes(-1))
                    // On a clock that is five seconds ahead.
                    : recordingId == Together.Second ? (Recorded.At(8), Recorded.At(18))
                    : (Recorded.At(0), Recorded.At(10)));

        public Task<(DateTimeOffset First, DateTimeOffset Last)?> FindTimingSpanAsync(Guid sessionId, CancellationToken ct) =>
            Task.FromResult<(DateTimeOffset, DateTimeOffset)?>(null);

        public Task<IReadOnlyList<RaceRoomTelemetrySample>> ReadSamplesAsync(
            Guid recordingId, RaceRoomTelemetrySample? after, int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RaceRoomTelemetrySample>>(
                after is null ? [.. Enumerable.Range(0, 11).Select(second => Recorded.Sample(second))] : []);

        public Task<IReadOnlyList<OperatingWindow>> ListOperatingWindowsAsync(Guid recordingId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OperatingWindow>>([]);
    }
}
