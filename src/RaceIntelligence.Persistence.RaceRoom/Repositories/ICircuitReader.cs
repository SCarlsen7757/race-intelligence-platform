namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Finds out where a circuit goes.</summary>
public interface ICircuitReader
{
    /// <summary>
    /// The lap to draw the session's circuit from, or null when no lap there has positions. It can be from
    /// another session on the same layout, because the circuit is the same.
    /// </summary>
    Task<DrivenLap?> FindLapWithPositionsAsync(Guid sessionId, CancellationToken ct);
}

/// <summary>One lap of one session.</summary>
public sealed record DrivenLap(Guid SessionId, int LapNumber);
