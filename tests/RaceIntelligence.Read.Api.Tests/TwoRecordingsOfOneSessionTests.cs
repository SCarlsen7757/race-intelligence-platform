using System.Net.Http.Json;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Read.Api.Features.GetTiming;
using RaceIntelligence.Read.Api.Features.ListLaps;
using RaceIntelligence.Read.Api.Features.ListSessions;
using RaceIntelligence.Read.Api.Shared;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests;

/// <summary>
/// Everything about one driver is found by the recording, and the timing by the session.
/// </summary>
/// <remarks>The first recording has the id of its session, so only the second one shows a mistake.</remarks>
[Collection(ReadAppCollection.Name)]
public sealed class TwoRecordingsOfOneSessionTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task Each_driver_has_their_own_telemetry_and_both_have_the_same_timing()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var ct = TestContext.Current.CancellationToken;
        var seed = new Seed(fixture);
        var start = DateTimeOffset.UtcNow.AddMinutes(-20);
        var session = await seed.SessionAsync(start, "Anna");
        var second = await seed.JoinAsync(session, start.AddMinutes(3), "Bo");
        await seed.LapAsync(session, 1);
        await seed.TelemetryAsync(session, lapNumber: 1, count: 5);
        (await GetAsync<SessionResponse>($"sessions/{session}")).ShouldNotBeNull().Recordings.Select(recording => recording.HasTelemetry).ShouldBe([true, false]);
        await seed.LapAsync(second, 4);
        await seed.TelemetryAsync(second, lapNumber: 4, count: 400, hasPositions: true,
            windows: [new(Corner.FrontLeft, Compound: 2, 90f, 70f, 110f, 410f, 200f, 600f)]);

        // Sent by the second one, and it belongs to the session that both are in.
        await seed.TimingAsync(second, [new() { EntryNumber = SessionEntry.Own, DisplayName = "Bo", SimDriverId = "two-recordings-bo", LastSeenAtUtc = start, CompletedLaps = 4 }], [new TimingSnapshot
        {
            SnapshotNumber = 0,
            CapturedAtUtc = start.AddMinutes(3),
            Cars = [new() { EntryNumber = SessionEntry.Own, Position = 1, PitLaneState = PitLaneState.OnTrack, FinishStatus = DriverFinishStatus.None }],
        }], [new() { EntryNumber = SessionEntry.Own, LapNumber = 4, Position = 6 }]);

        var found = (await GetAsync<SessionResponse>($"sessions/{second}")).ShouldNotBeNull();
        (found.SessionId, found.TrackName).ShouldBe((session, "Suzuka"));
        found.StartedAtUtc.ShouldBe(start, TimeSpan.FromMilliseconds(1));
        found.Recordings.Select(recording => (recording.RecordingId, recording.DriverName, recording.LapCount, recording.HasTelemetry, recording.EntryNumber))
            .ShouldBe([(session, "Anna", 1, true, 0), (second, "Bo", 1, true, 1)]);
        var listed = (await GetAsync<SessionPageResponse>("sessions?limit=100")).ShouldNotBeNull().Sessions;
        listed.ShouldNotContain(row => row.SessionId == second);
        listed.Single(row => row.SessionId == session).Recordings.Select(recording => recording.RecordingId).ShouldBe([session, second]);

        (await GetAsync<LapResponse[]>($"recordings/{second}/laps")).ShouldHaveSingleItem().LapNumber.ShouldBe(4);
        (await GetAsync<int[]>($"recordings/{second}/telemetry/laps")).ShouldBe([4]);
        (await GetAsync<int[]>($"recordings/{session}/telemetry/laps")).ShouldBe([1]);
        (await GetAsync<OperatingWindow[]>($"recordings/{second}/operating-windows")).ShouldHaveSingleItem();
        (await GetAsync<OperatingWindow[]>($"recordings/{session}/operating-windows")).ShouldBeEmpty();
        (await fixture.ReadClient.GetStringAsync($"/api/v1/recordings/{second}/map-lap", ct))
            .ShouldBe($$$"""{"lap":{"recordingId":"{{{second}}}","lapNumber":4}}""");
        (await GetAsync<CarTiming[]>($"sessions/{session}/timing")).ShouldHaveSingleItem()
            .ShouldSatisfyAllConditions(
                car => (car.DisplayName, car.EntryNumber).ShouldBe(("Bo", 1)),
                car => car.RecordingIds.ShouldBe([second]),
                car => car.Laps.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
                    lap => lap.Position.ShouldBe(6),
                    lap => lap.LapTimeMs.ShouldBe(96_500)));

        // It had a session of its own until it was known to be the same one, and a link to that still works.
        (await GetAsync<CarTiming[]>($"sessions/{second}/timing")).ShouldHaveSingleItem().DisplayName.ShouldBe("Bo");

        Task<T?> GetAsync<T>(string path) => fixture.ReadClient.GetFromJsonAsync<T>("/api/v1/" + path, ct);
    }
}
