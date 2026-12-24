namespace RaceIntelligence.Core.Storage;

/// <summary>Reads what everybody in a session has in common.</summary>
public interface ISessionReader
{
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);
}
