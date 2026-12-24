namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>Times as they are stored.</summary>
internal static class Milliseconds
{
    public static float? ToMs(this TimeSpan? time) => (float?)time?.TotalMilliseconds;

    public static float?[] ToMs(this IReadOnlyList<TimeSpan?> times) => [.. times.Select(ToMs)];

    public static DateTimeOffset? AddSeconds(this DateTimeOffset start, double? seconds) =>
        seconds is { } known ? start.AddSeconds(known) : null;
}
