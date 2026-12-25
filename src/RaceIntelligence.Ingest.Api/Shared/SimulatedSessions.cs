using RaceIntelligence.Core.Games;

namespace RaceIntelligence.Ingest.Api.Shared;

/// <summary>Sessions that nobody has driven. A server refuses them unless <see cref="IngestApiOptions.AllowSimulated"/> is on.</summary>
internal static class SimulatedSessions
{
    public static bool IsSimulated(string? connectorVersion) =>
        string.Equals(connectorVersion, GameVersionIdentity.SimulatorConnector, StringComparison.OrdinalIgnoreCase);
}
