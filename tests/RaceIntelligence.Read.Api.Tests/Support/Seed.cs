using RaceIntelligence.RaceRoom.Telemetry;
using System.Net.Http.Json;
using MessagePack;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Read.Api.Tests.Support;

/// <summary>
/// Puts a session, its laps and its telemetry into the database the way the collector does.
/// </summary>
/// <remarks>
/// <b>Seeds over HTTP through the real ingest API rather than writing rows.</b> Inserting directly
/// would be faster and would test less: the thing worth asserting is that what a collector posts is
/// what a dashboard reads back, across two services, two contracts and the promotion of RaceRoom's
/// channels at the storage boundary. A fixture that writes its own rows can only prove the read API
/// agrees with the fixture.
/// </remarks>
internal sealed class Seed(ReadAppFixture fixture)
{
    /// <summary>The simulator the ingest API is configured for. A session claiming another is refused.</summary>
    public const string GameKey = "raceroom";

    /// <summary>Creates a session and returns its id.</summary>
    public async Task<Guid> SessionAsync(DateTimeOffset? startedAt = null, string? playerName = null, string? simDriverId = null)
    {
        var id = Guid.CreateVersion7();

        var request = new RecordingCreateRequest(
            SchemaVersion: RaceIntelligence.Ingest.Contracts.SchemaVersion.Current,
            RecordingId: id,
            // Unique per session so tests never contend on one game_versions row.
            GameVersion: new GameVersionDto(GameKey, "RaceRoom Racing Experience", "1.2.3", 1, 0, $"test-{Guid.NewGuid():N}"),
            Capabilities: 0,
            TrackName: "Suzuka",
            LayoutName: "Grand Prix",
            LayoutLengthMeters: 5807f,
            SessionType: 3,

            SessionIteration: 1,
            StartedAtUtc: startedAt ?? DateTimeOffset.UtcNow,
            SimDriverId: simDriverId ?? $"sim-{id:N}",
            PlayerName: playerName ?? "Test Driver",
            CarName: "Test GT3 Car",
            CarClassName: "GT3",
            ManufacturerName: "Acme Motors",
            Details: RaceRoomDetails.ToJson(new RaceRoomSessionDetails { FuelUsageRate = 1, TyreWearRate = 3 }));

        var response = await PostJsonAsync("/api/v1/recordings", request);
        response.EnsureSuccessStatusCode();

        return id;
    }

    /// <summary>
    /// Adds what a second driver recorded of a session, and returns the id of that recording. It is not the id of
    /// the session, so this is what shows when one of the two is used for the other. Its car is entry 1.
    /// </summary>
    public async Task<Guid> JoinAsync(Guid sessionId, DateTimeOffset? startedAt = null, string? playerName = null)
    {
        var id = await SessionAsync(startedAt, playerName);
        await fixture.ExecuteAsync(
            """
            INSERT INTO session_entries (session_id, entry_number, display_name, finish_status, earlier_best_sector_times_ms, started_again)
            SELECT $1, 1, display_name, finish_status, earlier_best_sector_times_ms, started_again
            FROM session_entries WHERE session_id = $2
            """, sessionId, id);
        await fixture.ExecuteAsync("UPDATE recordings SET session_id = $1, entry_number = 1 WHERE id = $2", sessionId, id);
        await fixture.ExecuteAsync("UPDATE recording_entries SET session_id = $1, entry_number = 1 WHERE recording_id = $2", sessionId, id);
        await fixture.ExecuteAsync("DELETE FROM session_entries WHERE session_id = $1", id);
        await fixture.ExecuteAsync("DELETE FROM sessions WHERE id = $1", id);
        return id;
    }

    /// <summary>
    /// Records one lap against a session.
    /// </summary>
    /// <remarks>
    /// <paramref name="lapTime"/> defaults to a plausible time rather than to null, but passing an
    /// explicit null is meaningful and used: a lap that never completed has no time, and that case
    /// is what the JSON-shape tests are about.
    /// </remarks>
    public async Task LapAsync(
        Guid recordingId,
        int lapNumber,
        TimeSpan? lapTime = null,
        bool isValid = true,
        bool timed = true)
    {
        var request = new LapCompletedRequest(
            SchemaVersion: RaceIntelligence.Ingest.Contracts.SchemaVersion.Current,
            LapNumber: lapNumber,
            LapTime: timed ? lapTime ?? TimeSpan.FromSeconds(92.5 + lapNumber) : null,
            IsValid: isValid,
            Details: RaceRoomDetails.ToJson(new RaceRoomLapDetails(FuelUsed)));

        var response = await PostJsonAsync($"/api/v1/recordings/{recordingId}/laps", request);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Uploads <paramref name="count"/> telemetry samples for one lap, with values that vary by
    /// sequence number so a test can tell one sample from another.
    /// </summary>
    public async Task TelemetryAsync(Guid recordingId, int lapNumber, int count, long startSequence = 0,
        IReadOnlyList<OperatingWindow>? windows = null, bool hasPositions = false)
    {
        var anchor = DateTimeOffset.UtcNow;
        var samples = new List<RaceRoomReading>(count);

        for (int i = 0; i < count; i++)
        {
            long sequence = startSequence + i;
            var sample = Sample(recordingId, sequence, lapNumber, anchor.AddMilliseconds(sequence * 20));
            samples.Add(new RaceRoomReading(
                hasPositions
                    ? sample with { WorldPositionX = sequence, WorldPositionZ = sequence, TrackPositionFraction = (i + 0.5f) / count }
                    : sample with { WorldPositionX = null, WorldPositionZ = null },
                windows));
        }

        var batch = new TelemetryBatchRequest<RaceRoomReading>(
            RaceIntelligence.Ingest.Contracts.SchemaVersion.Current,
            recordingId,
            samples);

        await PostBatchAsync($"/api/v1/recordings/{recordingId}/telemetry:batch", batch);
    }

    /// <summary>Uploads the timing of a session, as a collector does.</summary>
    public async Task TimingAsync(
        Guid recordingId,
        IReadOnlyList<SessionEntry> entries,
        IReadOnlyList<TimingSnapshot> snapshots,
        IReadOnlyList<TimedLap>? laps = null,
        IReadOnlyList<PitVisit>? visits = null) =>
        await PostBatchAsync(
            $"/api/v1/recordings/{recordingId}/timing:batch",
            new TimingBatchRequest(RaceIntelligence.Ingest.Contracts.SchemaVersion.Current, recordingId, entries, snapshots, laps ?? [], visits ?? []));

    private async Task PostBatchAsync<T>(string path, T batch)
    {
        byte[] bytes = MessagePackSerializer.Serialize(batch, TelemetryMessagePackOptions.Default);

        using var message = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new ByteArrayContent(bytes),
        };
        message.Headers.Add("X-Api-Key", ReadAppFixture.IngestApiKey);

        var response = await fixture.IngestClient.SendAsync(message);
        response.EnsureSuccessStatusCode();
    }

    public const float FuelUsed = 2.4f;

    /// <summary>The speed a sample at <paramref name="sequence"/> is seeded with, so a test can assert on the exact value.</summary>
    public static float SpeedFor(long sequence) => 40f + sequence;

    /// <summary>The throttle a sample at <paramref name="sequence"/> is seeded with.</summary>
    public static float ThrottleFor(long sequence) => (sequence % 10) / 10f;

    public static float CamberFor(long sequence) => -0.06f + (sequence % 120) * 0.001f;

    private static RaceRoomTelemetrySample Sample(Guid recordingId, long sequence, int lapNumber, DateTimeOffset timestamp) => new()
    {
        RecordingId = recordingId,
        SequenceNumber = sequence,
        Timestamp = timestamp,
        SimulationTime = sequence * 0.1,
        Speed = SpeedFor(sequence),
        Throttle = ThrottleFor(sequence),
        Brake = 0f,
        Clutch = 0.25f,
        Steering = 0.1f,
        Gear = 4,
        EngineRpm = 6500f,
        FuelLeft = 40.2f,
        LapNumber = lapNumber,
        Sector = 1,
        Position = 3,
        TrackPositionFraction = 0.42f,
        WheelSpeedFl = 45.1f,
        WheelSpeedFr = 45.2f,
        WheelSpeedRl = 44.9f,
        WheelSpeedRr = 45.0f,
        TyrePressureFl = 180f,
        TyrePressureFr = 180f,
        TyrePressureRl = 175f,
        TyrePressureRr = 175f,
        TyreWearFl = 0.1f,
        TyreWearFr = 0.1f,
        TyreWearRl = 0.12f,
        TyreWearRr = 0.12f,
        TyreTempFlInner = 85f,
        TyreTempFlMiddle = 90f,
        TyreTempFlOuter = 88f,
        TyreGripFl = 0.97f,
        CamberFl = CamberFor(sequence),
    };

    private async Task<HttpResponseMessage> PostJsonAsync<T>(string path, T body)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        message.Headers.Add("X-Api-Key", ReadAppFixture.IngestApiKey);
        return await fixture.IngestClient.SendAsync(message);
    }
}
