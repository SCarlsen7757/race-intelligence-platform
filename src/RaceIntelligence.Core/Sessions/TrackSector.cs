namespace RaceIntelligence.Core.Sessions;

/// <summary>One sector of the track, and whether it is under yellow.</summary>
public sealed record TrackSector
{
    /// <summary>Where it begins, as a share of the lap's length. Null when the simulator does not say.</summary>
    public float? Start { get; init; }

    /// <summary>Null when the simulator does not say, which is not the same as a clear track.</summary>
    public bool? Yellow { get; init; }
}
