using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.DeleteAlias;

internal static class DeleteAliasEndpoint
{
    // The id is whatever the simulator calls the driver. In the path, some characters would not get through a proxy.
    internal static void MapDeleteAlias(this RouteGroupBuilder group) =>
        group.MapDelete("/people/{id:guid}/aliases", DeleteAliasAsync);

    private static async Task<IResult> DeleteAliasAsync(
        Guid id,
        string simKey,
        string simDriverId,
        PersonRepository people,
        IdentityDbContext db,
        CancellationToken ct)
    {
        if (!await people.RemoveAliasAsync(id, simKey, simDriverId, ct).ConfigureAwait(false))
        {
            return AliasNotFound(id, simKey, simDriverId);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>404: this person does not claim that simulator identity.</summary>
    private static IResult AliasNotFound(Guid personId, string simKey, string simDriverId) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Alias not found",
        detail: $"Person '{personId}' does not claim '{simDriverId}' in '{simKey}'.");
}
