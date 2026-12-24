using RaceIntelligence.Ingest.Api.Shared;

namespace RaceIntelligence.Ingest.Api.Features.AcceptsSimulated;

internal static class AcceptsSimulatedEndpoint
{
    /// <summary>204 if this server stores simulated sessions. The simulator asks before it sends anything.</summary>
    public static void MapAcceptsSimulated(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/simulated", (IConfiguration configuration) =>
            configuration.AllowsSimulated() ? Results.NoContent() : ProblemResults.SimulatedNotAccepted());
}
