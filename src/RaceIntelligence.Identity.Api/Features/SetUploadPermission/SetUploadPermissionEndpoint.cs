using System.Security.Claims;
using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.SetUploadPermission;

internal static class SetUploadPermissionEndpoint
{
    internal static void MapSetUploadPermission(this RouteGroupBuilder group) =>
        group.MapPut("/people/{id:guid}/uploads/{simKey}", SetUploadPermissionAsync);

    private static async Task<IResult> SetUploadPermissionAsync(
        Guid id,
        string simKey,
        SetUploadPermissionRequest request,
        ClaimsPrincipal user,
        PersonRepository people,
        CollectorKeyRepository keys,
        IdentityDbContext db,
        TimeProvider clock,
        ILogger<SetUploadPermissionRequest> logger,
        CancellationToken ct)
    {
        if (request.Allowed is not { } allowed)
        {
            return ProblemResults.Required(nameof(request.Allowed));
        }

        if (await people.FindAsync(id, ct).ConfigureAwait(false) is not { } person)
        {
            return ProblemResults.PersonNotFound(id);
        }

        var sim = simKey.Trim().ToLowerInvariant();
        await keys.SetUploadPermissionAsync(id, sim, allowed, clock.GetUtcNow(), ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        logger.LogInformation(
            "{Admin} set uploads from {Sim} to {Allowed} for {Person}.", user.Identity?.Name, sim, allowed, person.DisplayName);
        return Results.NoContent();
    }
}

public sealed record SetUploadPermissionRequest(bool? Allowed);
