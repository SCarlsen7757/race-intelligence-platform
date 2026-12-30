namespace RaceIntelligence.Collector.Plugins.Ingest;

/// <summary>Counts the seconds of a session in the game's own time, which stands still in a pause.</summary>
internal sealed class SessionTime
{
    private DateTimeOffset? _capturedAt;
    private double? _simulationTime;

    /// <summary>Never goes back, also when the game's clock does.</summary>
    public double Seconds { get; private set; }

    public void MoveTo(DateTimeOffset capturedAt, double? simulationTime)
    {
        var passed = simulationTime - _simulationTime ?? SinceCaptured(capturedAt);
        Seconds += Math.Max(0, passed);
        _capturedAt = capturedAt;
        _simulationTime = simulationTime;
    }

    /// <summary>
    /// For when the game gives no time of its own, such as while the player watches another car. The timing comes several
    /// times a second while the game goes on, so a longer time without it was a pause.
    /// </summary>
    private double SinceCaptured(DateTimeOffset capturedAt) =>
        (capturedAt - _capturedAt)?.TotalSeconds is { } passed and <= CarLaps.LongestGap ? passed : 0;
}
