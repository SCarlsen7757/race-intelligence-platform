using RaceIntelligence.Identity;
using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.CreatePerson;

internal static class CreatePersonEndpoint
{
    internal static void MapCreatePerson(this RouteGroupBuilder group) =>
        group.MapPost("/people", CreatePersonAsync);

    private static async Task<IResult> CreatePersonAsync(
        CreatePersonRequest request,
        PersonRepository people,
        IdentityDbContext db,
        TimeProvider clock,
        CancellationToken ct)
    {
        var displayName = request.DisplayName?.Trim();
        if (string.IsNullOrEmpty(displayName))
        {
            return ProblemResults.Required(nameof(request.DisplayName));
        }

        var person = people.Add(displayName, clock.GetUtcNow());
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        return Results.Created($"/api/v1/people/{person.Id}", PersonMapping.ToResponse(person));
    }
}

/// <summary>What a caller sends to assert a new person.</summary>
/// <param name="DisplayName">What to call them in the registry. A label, not an identity.</param>
public sealed record CreatePersonRequest(string? DisplayName);
