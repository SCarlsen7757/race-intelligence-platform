using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetSession;

internal static class GetSessionEndpoint
{
    internal static void MapGetSession(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}", GetSessionAsync);

    private static async Task<IResult> GetSessionAsync(
        Guid id,
        ISessionReader sessions,
        CancellationToken ct)
    {
        var row = await sessions.FindAsync(id, ct).ConfigureAwait(false);
        return row is null ? ProblemResults.SessionNotFound(id) : Results.Ok(row.ToResponse());
    }
}
