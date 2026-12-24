using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;

namespace RaceIntelligence.Read.RaceRoom.Features.ListOperatingWindows;

internal static class ListOperatingWindowsEndpoint
{
    internal static void MapListOperatingWindows(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/sessions/{id:guid}/operating-windows", ListOperatingWindowsAsync);

    /// <summary>The temperatures each tyre and brake works best in, for every compound that was used.</summary>
    private static async Task<IResult> ListOperatingWindowsAsync(
        Guid id,
        ISessionReader sessions,
        IRecordingReader recordings,
        CancellationToken ct) =>
        await sessions.ExistsAsync(id, ct).ConfigureAwait(false)
            ? Results.Ok(await recordings.ListOperatingWindowsAsync(id, ct).ConfigureAwait(false))
            : Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Session not found",
                detail: $"No session with id '{id}'.");
}
