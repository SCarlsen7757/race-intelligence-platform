using RaceIntelligence.Replay.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Replay.RaceRoom.Tests.Features.ControlReplay;

public sealed class ControlReplayTests
{
    [Fact]
    public async Task A_change_leaves_the_rest_as_it_was()
    {
        await using var app = new ReplayApp();
        var path = $"/api/replays/{(await app.StartAsync(Guid.NewGuid())).Body.GetProperty("replayId").GetGuid()}";

        await app.SendAsync(HttpMethod.Patch, path, new { speed = 2 });
        var paused = (await app.SendAsync(HttpMethod.Patch, path, new { paused = true })).Body;

        paused.GetProperty("state").GetString().ShouldBe("Paused");
        paused.GetProperty("speed").GetInt32().ShouldBe(2);
        (await app.SendAsync(HttpMethod.Patch, path, new { paused = false })).Body
            .GetProperty("state").GetString().ShouldBe("Playing");
    }

    [Fact]
    public async Task Another_speed_or_another_replay_is_refused()
    {
        await using var app = new ReplayApp();
        var id = (await app.StartAsync(Guid.NewGuid())).Body.GetProperty("replayId").GetGuid();

        (await app.SendAsync(HttpMethod.Patch, $"/api/replays/{id}", new { speed = 8 })).Status.ShouldBe(400);
        (await app.SendAsync(HttpMethod.Patch, $"/api/replays/{Guid.NewGuid()}", new { speed = 2 })).Status.ShouldBe(404);
    }
}
