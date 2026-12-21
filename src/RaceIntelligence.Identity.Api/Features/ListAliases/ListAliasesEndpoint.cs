using RaceIntelligence.Identity.Api.Shared;
using RaceIntelligence.Identity.Repositories;

namespace RaceIntelligence.Identity.Api.Features.ListAliases;

internal static class ListAliasesEndpoint
{
    internal static void MapListAliases(this RouteGroupBuilder group) =>
        group.MapGet("/aliases", ListAliasesAsync);

    /// <summary>
    /// Which simulator identities are already claimed in one simulator.
    /// </summary>
    /// <remarks>
    /// Half of the unmapped-driver worklist, and the half this service can answer honestly. The
    /// other half — which of a simulator's drivers nobody has claimed — is a diff against that
    /// simulator's own <c>drivers</c> table, which this service deliberately cannot reach. Whoever
    /// holds that table asks for this set and does the subtraction.
    /// </remarks>
    private static async Task<IResult> ListAliasesAsync(string? simKey, PersonRepository people, CancellationToken ct)
    {
        var key = simKey?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            return ProblemResults.Required(nameof(simKey));
        }

        var aliases = await people.ListAliasesAsync(key, ct).ConfigureAwait(false);
        return Results.Ok(aliases.Select(PersonMapping.ToResponse).ToList());
    }
}
