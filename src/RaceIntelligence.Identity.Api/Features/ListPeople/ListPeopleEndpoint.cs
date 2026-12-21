using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.ListPeople;

internal static class ListPeopleEndpoint
{
    internal static void MapListPeople(this RouteGroupBuilder group) =>
        group.MapGet("/people", ListPeopleAsync);

    private static async Task<IResult> ListPeopleAsync(PersonRepository people, CancellationToken ct)
    {
        var rows = await people.ListAsync(ct).ConfigureAwait(false);
        return Results.Ok(rows.Select(PersonMapping.ToResponse).ToList());
    }
}
