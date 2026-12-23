using System.Text.Json;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;

namespace RaceIntelligence.Ingest.Api.Features.UpdateSession;

internal static class UpdateSessionEndpoint
{
    internal static void MapUpdateSession(this RouteGroupBuilder group) =>
        group.MapPatch("/{id:guid}", UpdateSessionAsync);

    /// <summary>Applies partial updates (end time, extras) to an existing session. 404 if unknown.</summary>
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

        JsonElement? extras;
        try
        {
            extras = request.ExtrasJson is { } json ? JsonElement.Parse(json) : null;
        }
        catch (JsonException ex)
        {
            return ProblemResults.MalformedJson(nameof(request.ExtrasJson), ex.Message);
        }

        return await sessions.UpdateAsync(id, new SessionUpdate(request.EndedAtUtc, extras), ct).ConfigureAwait(false)
            ? Results.Ok(new { Id = id })
            : ProblemResults.SessionNotFound(id);
    }
}
