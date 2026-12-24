using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.ListLaps;

internal static class ListLapsEndpoint
{
    internal static void MapListLaps(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/laps", GetLapsAsync);

    private static async Task<IResult> GetLapsAsync(
        Guid id,
        IRecordingReader recordings,
        CancellationToken ct)
    {
        // Checked separately so an unknown recording is a 404 rather than an empty lap list, which
        // would be indistinguishable from a real one nobody finished a lap in.
        if (!await recordings.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.RecordingNotFound(id);
        }

        var laps = await recordings.ListLapsAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(laps.Select(l => l.ToResponse()).ToList());
    }
}
