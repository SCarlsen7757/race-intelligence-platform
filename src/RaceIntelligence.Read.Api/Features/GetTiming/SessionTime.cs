namespace RaceIntelligence.Read.Api.Features.GetTiming;

/// <summary>Counts the seconds of a session in the game's own time, which stands still in a pause.</summary>
internal sealed class SessionTime
{
    private DateTimeOffset? _capturedAt;
    private double? _simulationTime;

    /// <summary>Never goes back, also when the game's clock does.</summary>
    public double Seconds { get; private set; }

    public void MoveTo(DateTimeOffset capturedAt, double? simulationTime)
    {
        var passed = simulationTime - _simulationTime ?? (capturedAt - _capturedAt)?.TotalSeconds ?? 0;
        Seconds += Math.Max(0, passed);
        _capturedAt = capturedAt;
        _simulationTime = simulationTime;
    }
}
