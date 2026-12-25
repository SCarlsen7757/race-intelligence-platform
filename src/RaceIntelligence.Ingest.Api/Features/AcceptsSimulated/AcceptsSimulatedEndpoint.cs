using Microsoft.Extensions.Options;
using RaceIntelligence.Ingest.Api.Shared;

namespace RaceIntelligence.Ingest.Api.Features.AcceptsSimulated;

internal static class AcceptsSimulatedEndpoint
{
    /// <summary>204 if this server stores simulated sessions. The simulator asks before it sends anything.</summary>
    public static void MapAcceptsSimulated(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/simulated", (IOptions<IngestApiOptions> options) =>
            options.Value.AllowSimulated ? Results.NoContent() : ProblemResults.SimulatedNotAccepted());
}
