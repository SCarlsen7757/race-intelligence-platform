using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;

namespace RaceIntelligence.Ingest.Api.Features.UpdateSession;

internal static class UpdateSessionEndpoint
{
    internal static void MapUpdateSession(this RouteGroupBuilder group) =>
        group.MapPatch("/{id:guid}", UpdateSessionAsync);

    /// <summary>Applies partial updates (end time) to an existing session. 404 if unknown.</summary>
    private static async Task<IResult> UpdateSessionAsync(
        Guid id,
        SessionUpdateRequest request,
        ISessionWriter sessions,
        CancellationToken ct)
    {
        if (!SchemaVersion.IsSupported(request.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(request.SchemaVersion);
        }

        return await sessions.UpdateAsync(id, new SessionUpdate(request.EndedAtUtc), ct).ConfigureAwait(false)
            ? Results.Ok(new { Id = id })
            : ProblemResults.SessionNotFound(id);
    }
}
