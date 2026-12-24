using RaceIntelligence.Core.Games;

namespace RaceIntelligence.Ingest.Api.Shared;

/// <summary>
/// Sessions that nobody has driven. A server refuses them unless it is set to take them, because stored
/// ones look like any other and recorded data is never deleted.
/// </summary>
internal static class SimulatedSessions
{
    public static bool AllowsSimulated(this IConfiguration configuration) =>
        configuration.GetValue<bool>("Ingest:AllowSimulated");

    public static bool IsSimulated(string? connectorVersion) =>
        string.Equals(connectorVersion, GameVersionIdentity.SimulatorConnector, StringComparison.OrdinalIgnoreCase);
}
