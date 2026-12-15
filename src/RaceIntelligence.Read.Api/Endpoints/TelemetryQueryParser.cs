using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Read.Api.Endpoints;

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

    // Only manifest entries may become SQL identifiers. Groups can overlap individual names.
    internal static bool TryResolveChannels(
        string? requested,
        out List<RaceRoomChannels.Channel> channels,
        out string? unknown)
    {
        channels = [];
        unknown = null;

        if (string.IsNullOrWhiteSpace(requested))
        {
            return true;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (RaceRoomChannels.ByName.TryGetValue(name, out var channel))
            {
                if (seen.Add(channel.Name))
                {
                    channels.Add(channel);
                }

                continue;
            }

            if (RaceRoomChannels.ByGroup.TryGetValue(name, out var group))
            {
                foreach (var member in group)
                {
                    if (seen.Add(member))
                    {
                        channels.Add(RaceRoomChannels.ByName[member]);
                    }
                }

                continue;
            }

            unknown = name;
            return false;
        }

        return true;
    }
}
