namespace RaceIntelligence.Identity.Api.Features.ListSims;

internal static class ListSimsEndpoint
{
    internal static void MapListSims(this IEndpointRouteBuilder app) => app.MapGet("/sims", ListSims);

    /// <summary>The simulators this server runs, from <c>Identity:Sims:&lt;game key&gt;</c>.</summary>
    /// <remarks>What the landing page leads to, and what the portal offers to choose from. Nothing is refused for not being listed.</remarks>
    private static IResult ListSims(IConfiguration configuration) => Results.Ok(
        configuration.GetSection("Identity:Sims").GetChildren()
            .Select(sim => new SimResponse(sim.Key.ToLowerInvariant(), sim.Value ?? sim.Key))
            .OrderBy(sim => sim.Name, StringComparer.OrdinalIgnoreCase));
}

public sealed record SimResponse(string Key, string Name);
