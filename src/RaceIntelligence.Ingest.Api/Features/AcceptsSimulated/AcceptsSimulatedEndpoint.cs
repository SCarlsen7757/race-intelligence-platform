using RaceIntelligence.Core.Games;
using RaceIntelligence.Ingest.Api.Shared;

namespace RaceIntelligence.Ingest.Api.Features.AcceptsSimulated;

/// <summary>
/// Whether this server stores simulated sessions. Off unless it is set, because stored ones look like
/// any other and recorded data is never deleted. The simulator asks before it sends anything.
/// </summary>
internal static class AcceptsSimulatedEndpoint
{
    public static void MapAcceptsSimulated(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/v1/simulated", (IConfiguration configuration) =>
            configuration.AllowsSimulated() ? Results.NoContent() : ProblemResults.SimulatedNotAccepted());

    public static bool AllowsSimulated(this IConfiguration configuration) =>
        configuration.GetValue<bool>("Ingest:AllowSimulated");

    public static bool IsSimulated(string? connectorVersion) =>
        string.Equals(connectorVersion, GameVersionIdentity.SimulatorConnector, StringComparison.OrdinalIgnoreCase);
}
