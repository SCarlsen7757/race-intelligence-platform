using System.Net;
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
        recording.PlayerName.ShouldBe("Ayrton");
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
