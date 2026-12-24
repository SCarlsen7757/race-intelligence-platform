using RaceIntelligence.Replay.RaceRoom.Playback;

namespace RaceIntelligence.Replay.RaceRoom.Features.StartReplay;

/// <param name="SessionId">Also that of one of its recordings, which plays the whole session.</param>
internal sealed record StartReplayRequest(Guid SessionId);

internal static class StartReplayEndpoint
{
    internal static void MapStartReplay(this RouteGroupBuilder group) => group.MapPost("/", StartReplayAsync);

    private static async Task<IResult> StartReplayAsync(StartReplayRequest request, Replays replays, CancellationToken ct) =>
        await replays.PlayAsync(request.SessionId, ct).ConfigureAwait(false) switch
        {
            RunningReplay replay => Results.Ok(replay.Status()),
            SessionMissing => Results.Problem(
                statusCode: StatusCodes.Status404NotFound, title: "Session not found", detail: "This session is not stored."),
            NothingRecorded => Results.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Nothing to play",
                detail: "This session has no telemetry, so it cannot be played."),
            NotFinished => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Not finished",
                detail: "This session is still being driven. Watch it under Live now."),
            TooManyReplays { Max: var max } => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Too many replays",
                detail: max == 1
                    ? "Another replay is playing. It stops two minutes after the last viewer has left."
                    : $"{max} replays are playing already. One stops two minutes after its last viewer has left."),
        };
}
