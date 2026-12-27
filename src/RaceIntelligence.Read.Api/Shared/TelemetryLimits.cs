namespace RaceIntelligence.Read.Api.Shared;

public static class TelemetryLimits
{
    /// <summary>
    /// The most samples that are returned for one lap.
    /// </summary>
    /// <remarks>
    /// A generous lap at the collector's fastest rate: roughly ten minutes at 60 Hz. Long enough
    /// that no real lap trips it, small enough that tripping it means something is wrong and should
    /// be said rather than served.
    /// </remarks>
    public const int MaxSamplesPerLap = 36_000;

    /// <summary>
    /// The most samples that are returned of many laps together, when only a part of them is asked for.
    /// </summary>
    /// <remarks>The dashboard asks for about 20,000. It has to guess how many there are, so there is room for more.</remarks>
    public const int MaxSamplesOfManyLaps = 36_000;

    /// <summary>
    /// The most laps that are read in one request with all of their samples.
    /// </summary>
    /// <remarks>
    /// An overlay is two to four laps; this is deliberately roomier than that and still nowhere
    /// near a stint. It exists so "read the session by naming every lap" cannot creep in one lap at
    /// a time.
    /// </remarks>
    public const int MaxLapsPerRequest = 8;
}
