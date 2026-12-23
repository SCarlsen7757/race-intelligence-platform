using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.UpdatePerson;

internal static class UpdatePersonEndpoint
{
    internal static void MapUpdatePerson(this RouteGroupBuilder group) => group.MapPatch("/people/{id:guid}", UpdatePersonAsync);

    private static async Task<IResult> UpdatePersonAsync(
        Guid id,
        UpdatePersonRequest request,
        PersonRepository people,
        IdentityDbContext db,
        CancellationToken ct)
    {
        var displayName = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(displayName))
        {
            return ProblemResults.Required(nameof(request.DisplayName));
        }

        if (!await people.RenameAsync(id, displayName, ct).ConfigureAwait(false))
        {
            return ProblemResults.PersonNotFound(id);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Results.NoContent();
    }
}

public sealed record UpdatePersonRequest(string? DisplayName);
