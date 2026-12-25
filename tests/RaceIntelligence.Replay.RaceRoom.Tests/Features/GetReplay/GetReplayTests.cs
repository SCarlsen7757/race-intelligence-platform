using RaceIntelligence.Replay.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Replay.RaceRoom.Tests.Features.GetReplay;

public sealed class GetReplayTests
{
    [Fact]
    public async Task It_plays_to_the_end_and_is_remembered_after_that()
    {
        await using var app = new ReplayApp();
        var id = (await app.StartAsync(Guid.NewGuid())).Body.GetProperty("replayId").GetGuid();
        await app.SendAsync(HttpMethod.Patch, $"/api/replays/{id}", new { speed = 4 });

        var positions = new List<double>();
        string? state;
        do
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            // The live view writes the id without dashes.
            var (status, body) = await app.SendAsync(HttpMethod.Get, $"/api/replays/{id:N}");
            status.ShouldBe(200);
            state = body.GetProperty("state").GetString();
            body.GetProperty("drivers")[0].GetProperty("entryNumber").GetInt32().ShouldBe(1);
            body.GetProperty("drivers")[0].GetProperty("driverKey").GetString().ShouldBe(Recorded.DriverOf(1).ToString("N"));
            positions.Add(body.GetProperty("positionSeconds").GetDouble());
        }
        while (state == "Playing" && positions.Count < 200);

        state.ShouldBe("Ended");
        positions.ShouldBeInOrder();
        positions[^1].ShouldBe(10, 0.5);
    }

    [Fact]
    public async Task One_that_does_not_exist_is_not_found()
    {
        await using var app = new ReplayApp();

        (await app.SendAsync(HttpMethod.Get, $"/api/replays/{Guid.NewGuid()}")).Status.ShouldBe(404);
    }
}
