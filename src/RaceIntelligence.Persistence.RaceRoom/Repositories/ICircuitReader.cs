namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Finds out where a circuit goes.</summary>
public interface ICircuitReader
{
    /// <summary>
    /// The lap to draw the session's circuit from, or null when no lap there has positions. It can be from
    /// another session on the same layout, because the circuit is the same. One with more samples than
    /// <paramref name="mostSamples"/> is passed over, because nobody could read it.
    /// </summary>
    Task<DrivenLap?> FindLapWithPositionsAsync(Guid recordingId, int mostSamples, CancellationToken ct);
}

/// <summary>One lap of one session.</summary>
public sealed record DrivenLap(Guid RecordingId, int LapNumber);
