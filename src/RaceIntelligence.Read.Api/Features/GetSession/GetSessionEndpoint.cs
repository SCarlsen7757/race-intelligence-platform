using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetSession;

internal static class GetSessionEndpoint
{
    internal static void MapGetSession(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}", GetSessionAsync);

    /// <param name="id">The id of a recording finds its session too.</param>
    private static async Task<IResult> GetSessionAsync(
        Guid id,
        ISessionReader sessions,
        CancellationToken ct)
    {
        var session = await sessions.FindAsync(id, ct).ConfigureAwait(false);
        return session is null ? ProblemResults.SessionNotFound(id) : Results.Ok(session.ToResponse());
    }
}
