using RaceIntelligence.Replay.RaceRoom.Playback;

namespace RaceIntelligence.Replay.RaceRoom.Features.GetReplay;

internal static class GetReplayEndpoint
{
    internal static void MapGetReplay(this RouteGroupBuilder group) => group.MapGet("/{id:guid}", GetReplay);

    /// <summary>Every page that shows a replay keeps asking, which is also how the service knows that somebody watches.</summary>
    private static IResult GetReplay(Guid id, Replays replays)
    {
        if (replays.Find(id) is not { } replay)
        {
            return ReplayFeatures.NotFound();
        }

        replay.Watched();
        return Results.Ok(replay.Status());
    }
}
