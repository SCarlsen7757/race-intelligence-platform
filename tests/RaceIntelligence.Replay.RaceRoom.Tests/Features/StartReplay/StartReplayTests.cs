using RaceIntelligence.Replay.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Replay.RaceRoom.Tests.Features.StartReplay;

public sealed class StartReplayTests
{
    [Fact]
    public async Task Without_a_key_the_service_runs_and_says_that_replays_are_off()
    {
        await using var app = new ReplayApp(key: "");

        var (status, body) = await app.StartAsync(Guid.NewGuid());

        status.ShouldBe(503);
        body.GetProperty("title").GetString().ShouldBe("Replays are off");
    }

    [Fact]
    public async Task Two_can_play_at_once_and_a_second_start_joins_the_first()
    {
        await using var app = new ReplayApp();
        var session = Guid.NewGuid();

        var first = await app.StartAsync(session);
        var again = await app.StartAsync(session);
        var second = await app.StartAsync(Guid.NewGuid());
        var third = await app.StartAsync(Guid.NewGuid());

        first.Status.ShouldBe(200);
        first.Body.GetProperty("durationSeconds").GetDouble().ShouldBe(10);
        first.Body.GetProperty("state").GetString().ShouldBe("Playing");
        again.Body.GetProperty("replayId").GetGuid().ShouldBe(first.Body.GetProperty("replayId").GetGuid());
        second.Body.GetProperty("replayId").GetGuid().ShouldNotBe(first.Body.GetProperty("replayId").GetGuid());
        third.Status.ShouldBe(409);
    }

    [Fact]
    public async Task What_is_not_there_cannot_be_played()
    {
        await using var app = new ReplayApp();

        (await app.StartAsync(ReplayApp.Missing)).Status.ShouldBe(404);
        (await app.StartAsync(ReplayApp.WithoutTelemetry)).Status.ShouldBe(422);
        (await app.StartAsync(ReplayApp.StillDriven)).Status.ShouldBe(409);
    }
}
