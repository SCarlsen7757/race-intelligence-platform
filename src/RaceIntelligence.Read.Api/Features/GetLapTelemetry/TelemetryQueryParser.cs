using System.Diagnostics.CodeAnalysis;
using System.Globalization;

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
}
