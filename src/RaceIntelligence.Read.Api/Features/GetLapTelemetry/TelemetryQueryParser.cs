using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

internal static class TelemetryQueryParser
{
    internal static bool TryResolveLaps(string[]? values, out int[] laps, [NotNullWhen(false)] out string? error)
    {
        laps = [];
        if (values is null || values.Length == 0)
        {
            error = "is required; telemetry is read by lap.";
            return false;
        }

        if (values.Length != 1)
        {
            error = "must appear once, with lap numbers separated by commas.";
            return false;
        }

        var numbers = new SortedSet<int>();
        foreach (var part in values[0].Split(',', StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                error = part.Length == 0 ? "contains an empty lap number." : $"names '{part}', which is not a lap number.";
                return false;
            }

            numbers.Add(number);
        }

        laps = [.. numbers];
        error = null;
        return true;
    }

    // A group can overlap another group or an individual channel. Preserve the first occurrence.
    internal static bool TryResolveChannels(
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
}
