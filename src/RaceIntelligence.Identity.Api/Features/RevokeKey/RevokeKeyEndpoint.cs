using System.Security.Claims;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.RevokeKey;

internal static class RevokeKeyEndpoint
{
    internal static void MapRevokeKey(this RouteGroupBuilder group) =>
        group.MapDelete("/people/{id:guid}/keys/{keyId:guid}", RevokeKeyAsync);

    /// <summary>Stops a key from being accepted. Doing it again changes nothing.</summary>
    private static async Task<IResult> RevokeKeyAsync(
        Guid id,
        Guid keyId,
        ClaimsPrincipal user,
        CollectorKeyRepository keys,
        IdentityDbContext db,
        TimeProvider clock,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (await keys.FindAsync(id, keyId, ct).ConfigureAwait(false) is not { } key)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Key not found",
                detail: $"Person '{id}' has no key with id '{keyId}'.");
        }

        if (key.RevokedAt is null)
        {
            key.RevokedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            loggers.CreateLogger(typeof(RevokeKeyEndpoint)).LogInformation(
                "{Admin} revoked the key {Label} ({KeyId}).", user.Identity?.Name, key.Label, key.Id);
        }

        return Results.NoContent();
    }
}
