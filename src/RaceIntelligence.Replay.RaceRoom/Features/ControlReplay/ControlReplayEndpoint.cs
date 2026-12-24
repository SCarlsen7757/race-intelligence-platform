using RaceIntelligence.Replay.RaceRoom.Playback;

namespace RaceIntelligence.Replay.RaceRoom.Features.ControlReplay;

/// <summary>What is null stays as it is.</summary>
internal sealed record ControlReplayRequest(bool? Paused, int? Speed);

internal static class ControlReplayEndpoint
{
    internal static void MapControlReplay(this RouteGroupBuilder group) => group.MapPatch("/{id:guid}", ControlReplay);

    private static IResult ControlReplay(Guid id, ControlReplayRequest request, Replays replays)
    {
        if (replays.Find(id) is not { } replay)
        {
            return Results.NotFound();
        }

        if (request.Speed is not (null or 1 or 2 or Playhead.MaxSpeed))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest, title: "Unknown speed", detail: "The speed is 1, 2 or 4.");
        }

        replay.Watched();
        replay.Playhead.Speed = request.Speed ?? replay.Playhead.Speed;
        replay.Playhead.Paused = request.Paused ?? replay.Playhead.Paused;
        return Results.Ok(replay.Status());
    }
}
