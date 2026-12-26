using RaceIntelligence.Collector.Abstractions;

namespace RaceIntelligence.Collector;

/// <summary>Turns <c>--ingest</c> and <c>--no-ingest</c> into the setting that they stand for.</summary>
/// <remarks>
/// The command line of .NET needs a value for every switch, so it would be
/// <c>--Collector:Ingest:Enabled false</c>. Everything else is left as it is, so any setting can be given that way.
/// There is no switch for the live view, because a collector always sends it.
/// </remarks>
public static class CollectorCommandLine
{
    private static readonly Dictionary<string, string> Flags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["--ingest"] = $"{CollectorOptions.SectionName}:Ingest:Enabled=true",
        ["--no-ingest"] = $"{CollectorOptions.SectionName}:Ingest:Enabled=false",
    };

    public static string[] Expand(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return [.. args.Select(arg => Flags.GetValueOrDefault(arg, arg))];
    }
}
