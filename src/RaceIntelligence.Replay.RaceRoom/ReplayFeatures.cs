using RaceIntelligence.Replay.RaceRoom.Features.ControlReplay;
using RaceIntelligence.Replay.RaceRoom.Features.GetReplay;
using RaceIntelligence.Replay.RaceRoom.Features.StartReplay;
using RaceIntelligence.Replay.RaceRoom.Playback;

namespace RaceIntelligence.Replay.RaceRoom;

internal static class ReplayFeatures
{
    internal static void MapReplayFeatures(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/replays");
        group.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<Replays>().Enabled
                ? await next(context).ConfigureAwait(false)
                : Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Replays are off",
                    detail: "Replays are not set up on this server."));
        group.MapStartReplay();
        group.MapGetReplay();
        group.MapControlReplay();
    }

    internal static IResult NotFound() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Replay not found",
        detail: "This replay has stopped. Start it again from the stored session.");
}
