using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Shared;

/// <summary>Reads a comma-separated list of channels and channel groups.</summary>
internal static class ChannelQuery
{
    // A group can overlap another group or an individual channel. Preserve the first occurrence.
    internal static bool TryResolve(
        ITelemetryReader telemetry,
        string? requested,
        out List<string> channels,
        out string? unknown)
    {
        channels = [];
        unknown = null;

        if (string.IsNullOrWhiteSpace(requested))
        {
            return true;
        }

        HashSet<string> seen = [with(StringComparer.Ordinal)];

        foreach (var name in requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (telemetry.ResolveChannelNames(name) is not { } members)
            {
                unknown = name;
                return false;
            }

            foreach (var member in members)
            {
                if (seen.Add(member))
                {
                    channels.Add(member);
                }
            }
        }

        return true;
    }

    /// <summary>400: a name is misspelled. Leaving it out instead would draw a chart that lacks a line and not say why.</summary>
    internal static IResult Unknown(string parameter, string? name) => ProblemResults.InvalidQuery(
        parameter,
        $"names '{name}', which is neither a channel nor a channel group.");
}
