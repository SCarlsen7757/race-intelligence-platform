using RaceIntelligence.Identity.Client;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.ResolveKey;

internal static class ResolveKeyEndpoint
{
    internal static void MapResolveKey(this RouteGroupBuilder group) => group.MapPost("/keys/resolve", ResolveKeyAsync);

    /// <summary>Tells an ingest API or the live hub whose key a collector presented.</summary>
    private static async Task<IResult> ResolveKeyAsync(ResolveKeyRequest request, CollectorKeyRepository keys, CancellationToken ct)
    {
        var key = request.Digest is null ? null : await keys.FindActiveAsync(request.Digest, ct).ConfigureAwait(false);
        if (key?.Person is not { } person)
        {
            return Results.Ok(new ResolveKeyResponse { Accepted = false });
        }

        return Results.Ok(new ResolveKeyResponse
        {
            Accepted = true,
            Owner = new CollectorOwner(
                person.Id,
                key.Id,
                person.DisplayName,
                key.Label,
                [.. person.UploadPermissions.Select(permission => permission.SimKey)],
                [.. person.Aliases.Select(alias => new SimAccount(alias.SimKey, alias.SimDriverId))]),
        });
    }
}
