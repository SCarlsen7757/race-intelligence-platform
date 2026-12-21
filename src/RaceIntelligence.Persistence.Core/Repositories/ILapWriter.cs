using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Persistence.Core.Repositories;

public interface ILapWriter
{
    /// <summary>Atomically records the collector fields. Returns false if the session is missing.</summary>
    Task<bool> UpsertAsync(LapInfo lap, CancellationToken ct);
}
