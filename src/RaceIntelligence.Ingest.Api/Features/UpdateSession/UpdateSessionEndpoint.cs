using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Persistence.Core;

namespace RaceIntelligence.Ingest.Api.Features.UpdateSession;

internal static class UpdateSessionEndpoint
{
    internal static void MapUpdateSession(this RouteGroupBuilder group) =>
        group.MapPatch("/{id:guid}", UpdateSessionAsync);

    /// <summary>Applies partial updates (end time, extras) to an existing session. 404 if unknown.</summary>
    private static async Task<IResult> UpdateSessionAsync(
        Guid id,
        SessionUpdateRequest request,
        TelemetryDbContext db,
        CancellationToken ct)
    {
        if (!SchemaVersion.IsSupported(request.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(request.SchemaVersion);
        }

        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == id, ct).ConfigureAwait(false);
        if (session is null)
        {
            return ProblemResults.SessionNotFound(id);
        }

        if (request.EndedAtUtc is { } endedAt)
        {
            session.EndedAt = endedAt;
        }

        if (request.ExtrasJson is not null)
        {
            try
            {
                session.Extras = JsonElement.Parse(request.ExtrasJson);
            }
            catch (JsonException ex)
            {
                return ProblemResults.MalformedJson(nameof(request.ExtrasJson), ex.Message);
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.Ok(new { session.Id });
    }
}
