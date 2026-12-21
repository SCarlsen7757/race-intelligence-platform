using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.ListLaps;

internal static class ListLapsEndpoint
{
    internal static void MapListLaps(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/laps", GetLapsAsync);

    private static async Task<IResult> GetLapsAsync(
        Guid id,
        ISessionReader sessions,
        CancellationToken ct)
    {
        // Checked separately so an unknown session is a 404 rather than an empty lap list, which
        // would be indistinguishable from a real session nobody finished a lap in.
        if (!await sessions.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.SessionNotFound(id);
        }

        var laps = await sessions.ListLapsAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(laps.Select(l => l.ToResponse()).ToList());
    }
}
