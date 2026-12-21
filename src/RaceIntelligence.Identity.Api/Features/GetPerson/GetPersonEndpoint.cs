using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.GetPerson;

internal static class GetPersonEndpoint
{
    internal static void MapGetPerson(this RouteGroupBuilder group) =>
        group.MapGet("/people/{id:guid}", GetPersonAsync);

    private static async Task<IResult> GetPersonAsync(Guid id, PersonRepository people, CancellationToken ct)
    {
        var person = await people.FindAsync(id, ct).ConfigureAwait(false);
        return person is null ? ProblemResults.PersonNotFound(id) : Results.Ok(PersonMapping.ToResponse(person));
    }
}
