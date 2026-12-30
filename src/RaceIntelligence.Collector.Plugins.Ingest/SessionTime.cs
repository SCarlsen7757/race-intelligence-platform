namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>Counts the seconds of a session in the game's own time, which stands still in a pause.</summary>
internal sealed class SessionTime
{
    /// <summary>
    /// Seconds. The timing comes several times a second while the game goes on, so a longer time without it was a pause.
    /// Only for when the game gives no time of its own, such as while the player watches another car.
    /// </summary>
    private const double LongestStep = 2;

    private DateTimeOffset? _capturedAt;
    private double? _simulationTime;

    /// <summary>Never goes back, also when the game's clock does.</summary>
    public double Seconds { get; private set; }

    public void MoveTo(DateTimeOffset capturedAt, double? simulationTime)
    {
        var passed = simulationTime - _simulationTime ?? Math.Min((capturedAt - _capturedAt)?.TotalSeconds ?? 0, LongestStep);
        Seconds += Math.Max(0, passed);
        _capturedAt = capturedAt;
        _simulationTime = simulationTime;
    }
}
