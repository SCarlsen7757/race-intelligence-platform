using System.Net;
using System.Text.Json;
using RaceIntelligence.Core.Storage;
using System.Net.Http.Json;
using RaceIntelligence.Read.Api.Shared;
using RaceIntelligence.Read.Api.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Read.Api.Tests.Features.GetSession;

[Collection(ReadAppCollection.Name)]
public sealed class GetSessionTests(ReadAppFixture fixture)
{
    [Fact]
    public async Task a_seeded_session_comes_back_with_its_names_resolved()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var id = await new Seed(fixture).SessionAsync(playerName: "Ayrton");

        var session = await fixture.ReadClient.GetFromJsonAsync<SessionResponse>($"/api/v1/sessions/{id}");

        session.ShouldNotBeNull();
        session.SessionId.ShouldBe(id);
        session.TrackName.ShouldBe("Suzuka");
        session.LayoutName.ShouldBe("Grand Prix");
        session.LayoutId.ShouldNotBeNull();
        session.LayoutLengthMeters.ShouldBe(5807);
        var recording = session.Recordings.ShouldHaveSingleItem();
        recording.RecordingId.ShouldBe(id);
        recording.CarName.ShouldBe("Test GT3 Car");
        recording.DriverName.ShouldBe("Ayrton");
    }

    /// <summary>Everybody who can open the dashboard can read this.</summary>
    [Fact]
    public async Task drivers_are_told_apart_without_giving_away_the_id_of_their_account()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");
        var (seed, start) = (new Seed(fixture), DateTimeOffset.UtcNow);
        var account = $"account-{Guid.NewGuid():N}";
        var id = await seed.SessionAsync(playerName: "Anna", simDriverId: account + "-1");
        await seed.TimingAsync(
            id,
            [
                new() { EntryNumber = SessionEntry.Own, DisplayName = "Anna", SimDriverId = account + "-1", LastSeenAtUtc = start },
                new() { EntryNumber = 1, DisplayName = "Bo", SimDriverId = account + "-2", LastSeenAtUtc = start },
            ],
            [new TimingSnapshot { SnapshotNumber = 0, CapturedAtUtc = start, Cars = [] }],
            []);

        var session = await fixture.ReadClient.GetStringAsync($"/api/v1/sessions/{id}");
        var list = await fixture.ReadClient.GetStringAsync("/api/v1/sessions?limit=100");
        var timing = await fixture.ReadClient.GetStringAsync($"/api/v1/sessions/{id}/timing");

        (session + list + timing).ShouldNotContain(account);
        var drivers = JsonElement.Parse(timing).EnumerateArray().Select(car => car.GetProperty("driverId").GetGuid()).ToList();
        drivers.Distinct().Count().ShouldBe(2);
        JsonElement.Parse(session).GetProperty("recordings")[0].GetProperty("driverId").GetGuid().ShouldBe(drivers[0]);
    }

    [Fact]
    public async Task an_unknown_session_is_a_404_rather_than_an_empty_body()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var response = await fixture.ReadClient.GetAsync($"/api/v1/sessions/{Guid.CreateVersion7()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task a_session_reports_its_laps_samples_and_fastest_valid_lap()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Aspire app unavailable");

        var seed = new Seed(fixture);
        var id = await seed.SessionAsync();
        await seed.LapAsync(id, 1);
        await seed.LapAsync(id, 2);
        await seed.LapAsync(id, 3, TimeSpan.FromSeconds(80), isValid: false);
        await seed.TelemetryAsync(id, lapNumber: 1, count: 5);

        var session = await fixture.ReadClient.GetFromJsonAsync<SessionResponse>($"/api/v1/sessions/{id}");

        var recording = session.ShouldNotBeNull().Recordings.ShouldHaveSingleItem();
        recording.LapCount.ShouldBe(3);
        recording.BestLapMs.ShouldBe(93_500);
        // The number that decides whether a session is worth opening: laps without samples chart
        // nothing.
        recording.SampleCount.ShouldBe(5);
    }
}
