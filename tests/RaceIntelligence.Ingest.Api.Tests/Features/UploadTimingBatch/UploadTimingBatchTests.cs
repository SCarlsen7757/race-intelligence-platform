using System.Net;
using MessagePack;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Ingest.Api.Tests.Support;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests.Features.UploadTimingBatch;

[Collection(AspireAppCollection.Name)]
public sealed class UploadTimingBatchTests(AspireAppFixture fixture)
{
    private static readonly SessionEntry[] Entries =
    [
        new() { EntryNumber = 0, DisplayName = "Me", SimDriverId = "upload-Me" },
        new() { EntryNumber = 1, DisplayName = "Anna", SimDriverId = "upload-Anna" },
    ];

    private static TimingSnapshot Snapshot(int number, params int[] entries) => new()
    {
        SnapshotNumber = number,
        CapturedAtUtc = DateTimeOffset.UtcNow,
        Cars = [.. entries.Select(entry => new TimingCar { EntryNumber = entry, Position = entry + 1 })],
    };

    private static TimedLap Lap(int entry, int number) => new() { EntryNumber = entry, LapNumber = number, LapTimeMs = 90_000 };

    private static PitVisit Visit(int entry) =>
        new() { EntryNumber = entry, EnteredAtUtc = DateTimeOffset.UtcNow, InLap = 1, OutLap = 2, Seconds = 20, Stopped = true };

    private async Task<Guid> SessionAsync()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable.");
        var session = DtoFactory.RecordingCreateRequest();
        (await fixture.PostAsync("/api/v1/recordings", session)).StatusCode.ShouldBe(HttpStatusCode.OK);
        return session.RecordingId;
    }

    private Task<HttpStatusCode> PostAsync(Guid session, TimingBatchRequest? batch, string? key = null) =>
        PostAsync(session, MessagePackSerializer.Serialize(batch, TelemetryMessagePackOptions.Default), key);

    private async Task<HttpStatusCode> PostAsync(Guid session, byte[] body, string? key = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/recordings/{session}/timing:batch")
        {
            Content = new ByteArrayContent(body),
        };
        message.Headers.Add(CollectorKeyFormat.HeaderName, key ?? AspireAppFixture.ApiKey);
        using var response = await fixture.ApiClient.SendAsync(message, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    [Fact]
    public async Task Every_car_is_stored_once_however_often_it_is_sent()
    {
        var session = await SessionAsync();
        var batch = new TimingBatchRequest(
            SchemaVersion.Current, session, Entries, [Snapshot(0, 0, 1), Snapshot(1, 1, 0)], [Lap(0, 1), Lap(1, 1), Lap(1, 2)], [Visit(1)]);

        await using var db = await fixture.OpenDatabaseAsync();
        Task<object> DriverOfAsync(int entry) => IngestTestRequests.ScalarAsync(db,
            "SELECT driver.sim_driver_id FROM session_entries entry JOIN drivers driver ON driver.id = entry.driver_id WHERE entry.session_id = @id AND entry.entry_number = @entry",
            ("id", session), ("entry", entry));
        var recorder = await DriverOfAsync(0);

        (await PostAsync(session, batch)).ShouldBe(HttpStatusCode.OK);
        (await PostAsync(session, batch)).ShouldBe(HttpStatusCode.OK);

        (await IngestTestRequests.CountAsync(db, "SELECT count(*) FROM timing_cars WHERE recording_id = @id", ("id", session)))
            .ShouldBe(4);
        (await IngestTestRequests.CountAsync(db, "SELECT count(*) FROM session_entries WHERE session_id = @id", ("id", session))).ShouldBe(2);
        recorder.ShouldNotBe("upload-Me");
        (await DriverOfAsync(0)).ShouldBe(recorder, "whoever records is known from the start");
        (await DriverOfAsync(1)).ShouldBe("upload-Anna");
        (await IngestTestRequests.CountAsync(db, "SELECT count(*) FROM laps WHERE session_id = @id", ("id", session))).ShouldBe(3);
        (await IngestTestRequests.CountAsync(db, "SELECT count(*) FROM pit_visits WHERE session_id = @id", ("id", session))).ShouldBe(1);
    }

    [Fact]
    public async Task A_batch_that_does_not_hold_together_is_refused()
    {
        var session = await SessionAsync();
        var good = new TimingBatchRequest(SchemaVersion.Current, session, Entries, [Snapshot(0, 0)], [], []);
        TimingBatchRequest?[] bad =
        [
            null,
            good with { SchemaVersion = SchemaVersion.Current + 1 },
            good with { RecordingId = Guid.NewGuid() },
            good with { Entries = [.. Entries, null!] },
            good with { Entries = [.. Entries, Entries[0]] },
            good with { Entries = [Entries[0], Entries[1] with { SimDriverId = null }] },
            good with { Entries = [Entries[0], Entries[1] with { SimDriverId = "" }] },
            good with { Snapshots = [null!] },
            good with { Snapshots = [Snapshot(0) with { Cars = [null!] }] },
            good with { Snapshots = [Snapshot(0, 2)] },
            good with { Laps = [null!] },
            good with { Laps = [Lap(2, 1)] },
            good with { PitVisits = [null!] },
            good with { PitVisits = [Visit(2)] },
        ];

        foreach (var batch in bad)
        {
            (await PostAsync(session, batch)).ShouldBe(HttpStatusCode.BadRequest);
        }

        foreach (var lists in new[]
        {
            "null,[],[],[]", "[],null,[],[]", "[],[],null,[]", "[],[],[],null", "[],[],[]",
            "[[0,null]],[],[],[]", "[[0]],[],[],[]", "[],[[0,0]],[],[]", "[],[],[[0]],[]",
        })
        {
            var body = MessagePackSerializer.ConvertFromJson($"[{SchemaVersion.Current},\"{session}\",{lists}]");
            (await PostAsync(session, body)).ShouldBe(HttpStatusCode.BadRequest);
        }

        (await PostAsync(session, good)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_whoever_uploads_the_session_may_add_its_timing()
    {
        var session = await SessionAsync();
        var batch = new TimingBatchRequest(SchemaVersion.Current, session, Entries, [Snapshot(0, 0)], [], []);

        (await PostAsync(session, batch, await fixture.AddDriverAsync())).ShouldBe(HttpStatusCode.Forbidden);

        var unknown = Guid.CreateVersion7();
        (await PostAsync(unknown, batch with { RecordingId = unknown })).ShouldBe(HttpStatusCode.NotFound);
    }
}
