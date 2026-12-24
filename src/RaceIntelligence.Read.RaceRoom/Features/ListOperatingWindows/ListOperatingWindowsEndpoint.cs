using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;

namespace RaceIntelligence.Read.RaceRoom.Features.ListOperatingWindows;

internal static class ListOperatingWindowsEndpoint
{
    internal static void MapListOperatingWindows(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/recordings/{id:guid}/operating-windows", ListOperatingWindowsAsync);

    /// <summary>The temperatures each tyre and brake works best in, for every compound that was used.</summary>
    private static async Task<IResult> ListOperatingWindowsAsync(
        Guid id,
        IRecordingReader recordings,
        IPlaybackReader playback,
        CancellationToken ct) =>
        await recordings.ExistsAsync(id, ct).ConfigureAwait(false)
            ? Results.Ok(await playback.ListOperatingWindowsAsync(id, ct).ConfigureAwait(false))
            : Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Recording not found",
                detail: $"No recording with id '{id}'.");
}
